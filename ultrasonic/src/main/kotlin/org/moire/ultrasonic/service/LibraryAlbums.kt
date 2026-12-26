/*
 * LibraryAlbums.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.domain.Album
import timber.log.Timber

/** Short album lists for the Library's shelves and tiles: the server's and the phone's. */
class LibraryAlbums(
    private val musicServiceFactory: MusicServiceFactory,
    private val activeServerProvider: ActiveServerProvider,
    private val unifiedLibrary: UnifiedLibraryRepository
) {
    // A screen full of genres must not send the server a burst of requests.
    @OptIn(ExperimentalCoroutinesApi::class)
    private val few = Dispatchers.IO.limitedParallelism(2)
    private val genreCovers = ConcurrentHashMap<String, Album>()

    @Volatile
    private var drawn: Pair<String, List<Album>>? = null

    /** Empty when there is nothing to show, or the list needs a server and there is none. */
    suspend fun load(type: AlbumListType, size: Int): List<Album> = withContext(Dispatchers.IO) {
        val offline = activeServerProvider.isOffline()
        // Only a server knows what was played; the phone's files have no play counts.
        val played = type == AlbumListType.RECENT || type == AlbumListType.FREQUENT
        if (offline && played) return@withContext emptyList()
        if (type == AlbumListType.RANDOM) return@withContext random(size)
        val server = fetch(type, size, null)
        if (played) server else unifiedLibrary.withSdAlbums(server, type, null, size)
    }

    /** [isWhole] is false when a part of them could not be loaded. */
    class All(val albums: List<Album>, val isWhole: Boolean)

    /** Every album, by name. */
    suspend fun all(): All = withContext(Dispatchers.IO) {
        val found = LinkedHashMap<String, Album>()
        var page: List<Album>?
        do {
            val before = found.size
            page = fetchOrNull(AlbumListType.SORTED_BY_NAME, PAGE, null, before)
            page?.forEach { found.putIfAbsent(it.id, it) }
            // One that repeats itself has no more: some servers leave out where to start.
        } while (page?.size == PAGE && found.size > before)
        All(unifiedLibrary.withSdAlbums(found.values.toList()), page != null)
    }

    /** The same ones for an hour: an album seen on Home is still there on the way back. */
    private suspend fun random(size: Int): List<Album> {
        val hour = TimeUnit.MILLISECONDS.toHours(System.currentTimeMillis())
        val key = "${activeServerProvider.getActiveServer().id}|$hour"
        drawn?.let { (drawnFor, albums) -> if (drawnFor == key) return albums }
        val type = AlbumListType.RANDOM
        return unifiedLibrary.withSdAlbums(fetch(type, size, null), type, null, size)
            .also { if (it.isNotEmpty()) drawn = key to it }
    }

    /** An album of [genre] whose cover stands for it; asked once per server and genre. */
    suspend fun coverOf(genre: String): Album? = withContext(few) {
        val key = "${activeServerProvider.getActiveServer().id}|$genre"
        genreCovers[key] ?: unifiedLibrary
            .withSdAlbums(fetch(AlbumListType.BY_GENRE, 1, genre), AlbumListType.BY_GENRE, genre, 1)
            .firstOrNull()?.also { genreCovers[key] = it }
    }

    private fun fetch(type: AlbumListType, size: Int, genre: String?) =
        fetchOrNull(type, size, genre).orEmpty()

    @Suppress("TooGenericExceptionCaught") // the phone's albums still show without the server
    private fun fetchOrNull(
        type: AlbumListType,
        size: Int,
        genre: String?,
        offset: Int = 0
    ): List<Album>? = try {
        val service = musicServiceFactory.getMusicService()
        if (activeServerProvider.shouldUseId3Tags() || activeServerProvider.isOffline()) {
            service.getAlbumList2(type, size, offset, genre, null)
        } else if (genre == null) {
            service.getAlbumList(type, size, offset, null)
        } else {
            emptyList()
        }
    } catch (cancelled: CancellationException) {
        throw cancelled
    } catch (e: Exception) {
        Timber.w(e, "Could not load the %s albums", type)
        null
    }

    private companion object {
        /** As many as a server gives at once. */
        const val PAGE = 500
    }
}
