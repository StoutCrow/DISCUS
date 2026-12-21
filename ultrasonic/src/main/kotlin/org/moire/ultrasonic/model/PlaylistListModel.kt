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
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LocalPlaylists
import org.moire.ultrasonic.data.OverlayPlaylists
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.util.CacheCleaner
import org.moire.ultrasonic.util.CommunicationError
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
}
