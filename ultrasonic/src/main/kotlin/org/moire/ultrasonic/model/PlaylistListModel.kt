/*
 * PlaylistListModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.model

import android.content.Context
import androidx.lifecycle.LiveData
import androidx.lifecycle.MutableLiveData
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.adapters.PlaylistPreview
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LocalPlaylists
import org.moire.ultrasonic.data.OverlayPlaylists
import org.moire.ultrasonic.data.isLocalPlaylistId
import org.moire.ultrasonic.data.isOverlayPlaylistId
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.isMadeListId
import org.moire.ultrasonic.service.isSmartListId
import org.moire.ultrasonic.util.CacheCleaner
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.util.UiModes
import timber.log.Timber

/**
 * Provides a ViewModel which contains the list of available Playlists
 */
@Suppress("LongParameterList") // Koin-injected collaborators
class PlaylistListModel(
    applicationContext: Context,
    activeServerProvider: ActiveServerProvider,
    musicServiceFactory: MusicServiceFactory,
    communicationError: CommunicationError,
    private val cacheCleaner: CacheCleaner,
    private val localPlaylists: LocalPlaylists,
    private val overlayPlaylists: OverlayPlaylists
) : GenericListModel(
    applicationContext,
    activeServerProvider,
    musicServiceFactory,
    communicationError
) {
    private val playlists: MutableLiveData<List<Playlist>> = MutableLiveData()

    // A screen full of playlists must not send the server a burst of requests.
    @OptIn(ExperimentalCoroutinesApi::class)
    private val few = Dispatchers.IO.limitedParallelism(2)
    private val previews = ConcurrentHashMap<String, PlaylistPreview>()

    /** How many songs [playlist] has and the first cover in it; read once per visit. */
    @Suppress("TooGenericExceptionCaught") // a row without its cover still works
    suspend fun preview(playlist: Playlist): PlaylistPreview? = withContext(few) {
        val id = playlist.id
        previews[id]?.let { return@withContext it }
        if (isMadeListId(id)) {
            // Which of its songs are here is only known on its page.
            val picture = localPlaylists.picture(id, PICTURE_PX)
            return@withContext PlaylistPreview(playlist.songCount.toIntOrNull() ?: 0, null, picture)
                .also { previews[id] = it }
        }
        val tracks = try {
            when {
                isOverlayPlaylistId(id) -> overlayPlaylists.tracks(id)

                // Its songs are only known after looking at the whole library.
                isSmartListId(id) -> return@withContext null

                isLocalPlaylistId(id) -> localPlaylists.tracks(id)

                // Simple mode asks the server for nothing that is not needed.
                !UiModes.profile.animations -> return@withContext null

                else -> musicServiceFactory.getMusicService().getPlaylist(id, playlist.name)
                    .getTracks()
            }
        } catch (e: Exception) {
            Timber.i(e, "No preview for a playlist")
            return@withContext null
        }
        PlaylistPreview(tracks.size, tracks.firstOrNull { !it.coverArt.isNullOrEmpty() })
            .also { previews[id] = it }
    }

    /** The first cover in [playlist], when its row has been shown. */
    fun coverOf(playlist: Playlist) = previews[playlist.id]?.cover

    /**
     * Retrieves the Playlists in a LiveData
     */
    fun getItems(refresh: Boolean): LiveData<List<Playlist>> {
        // Don't reload the data if navigating back to the view that was active before.
        // This way, we keep the scroll position
        if (playlists.value?.isEmpty() != false || refresh) {
            backgroundLoadFromServer(refresh)
        }
        return playlists
    }

    /**
     * Removes a deleted Playlist from the current list
     */
    fun onPlaylistDeleted(playlist: Playlist) {
        playlists.postValue(playlists.value.orEmpty() - playlist)
    }

    override fun load(
        isOffline: Boolean,
        useId3Tags: Boolean,
        musicService: MusicService,
        refresh: Boolean
    ) {
        super.load(isOffline, useId3Tags, musicService, refresh)
        previews.clear()

        // The server is optional: local playlists from M3U files still show without it.
        val result = serverOrNull { musicService.getPlaylists(refresh) }

        @Suppress("TooGenericExceptionCaught") // a broken M3U must never hide server lists
        val local = try {
            localPlaylists.list()
        } catch (e: Exception) {
            Timber.w(e, "Could not list local playlists")
            emptyList()
        }

        @Suppress("TooGenericExceptionCaught") // same: never hide the server lists
        val onDevice = try {
            overlayPlaylists.list()
        } catch (e: Exception) {
            Timber.w(e, "Could not list playlists stored on this device")
            emptyList()
        }
        playlists.postValue(result.orEmpty() + local + onDevice)

        if (!isOffline && result != null) cacheCleaner.cleanPlaylists(result)
    }

    private companion object {
        const val PICTURE_PX = 160
    }
}
