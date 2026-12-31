/*
 * AlbumExtrasModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import androidx.lifecycle.LiveData
import androidx.lifecycle.ViewModel
import androidx.lifecycle.asLiveData
import androidx.lifecycle.viewModelScope
import java.io.IOException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.data.isSdCardId
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicServiceFactory
import timber.log.Timber

/** What an album's page shows besides its songs: the discs of it, and more by its artist. */
class AlbumExtrasModel(
    private val services: MusicServiceFactory,
    private val library: UnifiedLibraryRepository,
    private val shelf: DiscShelf
) : ViewModel() {
    data class Extras(
        val owned: List<DiscFormat> = emptyList(),
        val wanted: List<DiscFormat> = emptyList(),
        val albums: List<Album> = emptyList()
    )

    private val known = MutableStateFlow<Disc?>(null)

    /** The album as a disc, once its songs told whose it is and from when. */
    val album: Disc? get() = known.value
    private val more = MutableStateFlow<List<Album>>(emptyList())

    val extras: LiveData<Extras> by lazy {
        combine(shelf.state, known, more) { _, disc, albums ->
            val found = disc?.let { shelf.about(it) }
            Extras(found?.owned.orEmpty(), found?.wanted.orEmpty(), albums)
        }.asLiveData()
    }

    fun load(id: String?, name: String?, songs: List<Track>) {
        if (album != null || name.isNullOrEmpty()) return
        val artist = songs.map { it.artist }.distinct().singleOrNull()
        val year = songs.mapNotNull { it.year }.distinct().singleOrNull()
        known.value = Disc(DiscFormat.CD, artist.orEmpty(), name, year?.takeIf { it > 0 })
        val artistId = songs.map { it.artistId }.distinct().singleOrNull()
        viewModelScope.launch(Dispatchers.IO) {
            shelf.refresh()
            if (artistId == null) return@launch
            more.value = albumsOf(artistId, artist).filter { it.id != id && it.title != name }
                .sortedByDescending { it.year ?: 0 }.take(MOST)
        }
    }

    // Without them the page is still whole, so no failure here is worth a message.
    @Suppress("TooGenericExceptionCaught")
    private fun albumsOf(id: String, name: String?): List<Album> = try {
        if (isSdCardId(id)) {
            library.directory(id)?.getAlbums().orEmpty()
        } else {
            val there = services.getMusicService().getAlbumsOfArtist(id, name, false)
            library.withSdAlbumsOfArtist(name, there)
        }
    } catch (e: Exception) {
        Timber.i(e, "No more albums by the artist")
        emptyList()
    }

    fun own(disc: Disc) {
        viewModelScope.launch(Dispatchers.IO) {
            try {
                shelf.own(disc)
            } catch (e: IOException) {
                Timber.w(e, "The disc could not be saved")
            }
        }
    }

    private companion object {
        const val MOST = 10
    }
}
