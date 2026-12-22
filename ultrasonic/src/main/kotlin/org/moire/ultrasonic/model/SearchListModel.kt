/*
 * SearchListModel.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.content.Context
import androidx.lifecycle.MutableLiveData
import androidx.lifecycle.viewModelScope
import java.util.concurrent.atomic.AtomicLong
import kotlinx.coroutines.CoroutineExceptionHandler
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.SdCardTrackEntry
import org.moire.ultrasonic.data.toTrack
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.SearchCriteria
import org.moire.ultrasonic.domain.SearchResult
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.util.Debouncer
import org.moire.ultrasonic.util.QueryDedupe
import org.moire.ultrasonic.util.Settings
import timber.log.Timber

class SearchListModel(
    applicationContext: Context,
    activeServerProvider: ActiveServerProvider,
    musicServiceFactory: MusicServiceFactory,
    communicationError: CommunicationError,
    private val playbackQueue: PlaybackQueueActions,
    private val sdCardLibraryDao: SdCardLibraryDao
) : GenericListModel(
    applicationContext,
    activeServerProvider,
    musicServiceFactory,
    communicationError
) {

    var searchResult: MutableLiveData<SearchResult?> = MutableLiveData()

    /** What the results on screen are for; empty before a search. */
    var query = ""
        private set

    // Numbers each search: only the newest one may publish, a slow older answer is dropped.
    private val newestSearch = AtomicLong()

    private val liveSearchScope = CoroutineScope(
        viewModelScope.coroutineContext +
            CoroutineExceptionHandler { _, e -> Timber.w(e, "Live search failed") }
    )
    private val liveSearch = Debouncer(liveSearchScope)
    private val answered = QueryDedupe()

    /**
     * Search while the user types: waits for a pause, skips very short text, and a newer
     * query replaces a pending or running one. Submitting the search still works as before.
     */
    fun searchAsYouType(query: String) {
        val trimmed = query.trim()
        if (trimmed.isEmpty()) return clear()
        if (trimmed.length < MIN_LIVE_QUERY_LENGTH || answered.isAnswered(trimmed)) {
            // Too short, or the screen already shows this query: drop anything still pending.
            liveSearch.cancel()
            return
        }
        liveSearch.submit { search(trimmed) }
    }

    /** Back to the page before a search. */
    private fun clear() {
        liveSearch.cancel()
        newestSearch.incrementAndGet()
        answered.reset()
        query = ""
        searchResult.value = null
    }

    /**
     * Searches the active server (or the offline download catalog) and the SD-card local
     * library together, so both feel like one library instead of two separate lists
     * (docs/local-library-design.md). Server/download results are not reordered; SD-card
     * matches are appended, deduplicated against the existing download catalog results.
     */
    suspend fun search(query: String): SearchResult? {
        val maxArtists = Settings.maxArtists
        val maxAlbums = Settings.maxAlbums
        val maxSongs = Settings.maxSongs
        val ticket = newestSearch.incrementAndGet()
        this.query = query

        return withContext(Dispatchers.IO) {
            val criteria = SearchCriteria(query, maxArtists, maxAlbums, maxSongs)
            val service = musicServiceFactory.getMusicService()
            // Server unreachable: the local matches still show (serverOrNull).
            val result = serverOrNull { service.search(criteria) } ?: SearchResult()

            // Dedup by artist/album/title, not path: a server path is relative to the
            // server's library root while an SD-card path is an absolute device path, so
            // the same song never has equal paths across the two sources.
            val existingKeys = result.songs.map(::trackKey).toSet()
            val sdEntries = if (Settings.scanSdCardEnabled) {
                sdCardLibraryDao.search(query.trim().lowercase())
            } else {
                emptyList()
            }
            val sdSongs = sdEntries
                .map(SdCardTrackEntry::toTrack)
                .filter { trackKey(it) !in existingKeys }
                .take((maxSongs - result.songs.size).coerceAtLeast(0))

            val allSongs = result.songs + sdSongs
            val merged = if (sdSongs.isEmpty()) result else result.copy(songs = allSongs)

            if (ticket == newestSearch.get()) {
                searchResult.postValue(merged)
                answered.markAnswered(query)
            }
            merged
        }
    }

    /**
     * Enqueue a single song for playback. Runs on the ViewModel's scope so the
     * enqueue outlives the fragment that triggered it.
     */
    fun playSong(song: Track, append: Boolean) {
        launchWithErrorHandler {
            playbackQueue.playAppended(song, replaceQueue = !append)
        }
    }

    fun trimResultLength(
        result: SearchResult,
        maxArtists: Int = Settings.defaultArtists,
        maxAlbums: Int = Settings.defaultAlbums,
        maxSongs: Int = Settings.defaultSongs
    ): SearchResult = SearchResult(
        artists = result.artists.take(maxArtists),
        albums = result.albums.take(maxAlbums),
        songs = result.songs.take(maxSongs)
    )
}

// Live search starts at two characters: one letter matches nearly everything.
private const val MIN_LIVE_QUERY_LENGTH = 2
