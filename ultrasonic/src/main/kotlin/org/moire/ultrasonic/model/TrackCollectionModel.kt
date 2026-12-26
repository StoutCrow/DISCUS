/*
 * TrackCollectionModel.kt
 * Copyright (C) 2009-2021 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.content.Context
import androidx.lifecycle.MutableLiveData
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LocalPlaylists
import org.moire.ultrasonic.data.OverlayPlaylists
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.data.isLocalPlaylistId
import org.moire.ultrasonic.data.isOverlayPlaylistId
import org.moire.ultrasonic.data.isSdCardId
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.MadeListPage
import org.moire.ultrasonic.service.CachedMusicService
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.DownloadState
import org.moire.ultrasonic.service.Mix
import org.moire.ultrasonic.service.Mixes
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.util.Util
import timber.log.Timber

private const val SONGS_PAGE = 200

/*
* Model for retrieving different collections of tracks from the API
*/
@Suppress("LongParameterList") // Koin-injected collaborators
class TrackCollectionModel(
    applicationContext: Context,
    activeServerProvider: ActiveServerProvider,
    musicServiceFactory: MusicServiceFactory,
    communicationError: CommunicationError,
    private val downloadManager: DownloadManager,
    private val unifiedLibrary: UnifiedLibraryRepository,
    private val localPlaylists: LocalPlaylists,
    private val overlayPlaylists: OverlayPlaylists,
    private val mixes: Mixes
) : GenericListModel(
    applicationContext,
    activeServerProvider,
    musicServiceFactory,
    communicationError
) {

    val currentList: MutableLiveData<List<MusicDirectory.Child>> = MutableLiveData()
    private var loadedUntil: Int = 0
    private var albumRefreshJob: Job? = null

    /*
     * Especially when dealing with indexes, this method can return Albums, Entries or a mix of both!
     */
    suspend fun getMusicDirectory(refresh: Boolean, id: String, name: String?) {
        albumRefreshJob?.cancel()
        withContext(Dispatchers.IO) {
            unifiedLibrary.directory(id)?.let {
                currentListIsSortable = true
                updateList(it)
                return@withContext
            }
            val service = musicServiceFactory.getMusicService()
            val musicDirectory = service.getMusicDirectory(id, name, refresh)
            currentListIsSortable = true
            updateList(unifiedLibrary.withSdTracksOfAlbum(musicDirectory.getChildren()))
        }
    }

    suspend fun getAlbum(refresh: Boolean, id: String, name: String?) {
        albumRefreshJob?.cancel()
        withContext(Dispatchers.IO) {
            unifiedLibrary.directory(id)?.let {
                currentListIsSortable = true
                updateList(it)
                return@withContext
            }
            val service = musicServiceFactory.getMusicService()
            val musicDirectory: MusicDirectory = service.getAlbumAsDir(id, name, refresh)
            currentListIsSortable = true
            updateList(unifiedLibrary.withSdTracksOfAlbum(musicDirectory.getChildren()))
        }
    }

    @Suppress("TooGenericExceptionCaught") // A failed refresh must leave cached content visible.
    suspend fun getAlbumWithBackgroundRefresh(id: String, name: String?, useId3Tags: Boolean) {
        albumRefreshJob?.cancel()
        if (isSdCardId(id)) {
            getAlbum(false, id, name)
            return
        }
        val service = musicServiceFactory.getMusicService()
        val cached = withContext(Dispatchers.IO) {
            (service as? CachedMusicService)?.getCachedAlbumDirectory(id, useId3Tags)
        }
        if (cached == null) {
            if (useId3Tags) getAlbum(false, id, name) else getMusicDirectory(false, id, name)
            return
        }

        currentListIsSortable = true
        currentList.value = withContext(Dispatchers.IO) {
            unifiedLibrary.withSdTracksOfAlbum(cached.getChildren())
        }
        albumRefreshJob = viewModelScope.launch {
            try {
                val fresh = withContext(Dispatchers.IO) {
                    if (useId3Tags) {
                        service.getAlbumAsDir(id, name, true)
                    } else {
                        service.getMusicDirectory(id, name, true)
                    }
                }
                currentList.value = withContext(Dispatchers.IO) {
                    unifiedLibrary.withSdTracksOfAlbum(fresh.getChildren())
                }
            } catch (exception: CancellationException) {
                throw exception
            } catch (exception: Exception) {
                Timber.w(exception, "Could not refresh cached album")
            }
        }
    }

    suspend fun getSongsForGenre(genre: String, count: Int, offset: Int, append: Boolean) {
        // Handle the logic for endless scrolling:
        // If appending the existing list, set the offset from where to load
        var newOffset = offset
        if (append) newOffset += (count + loadedUntil)

        withContext(Dispatchers.IO) {
            val service = musicServiceFactory.getMusicService()
            // Server unreachable: the local tracks of the genre still show (serverOrNull).
            val server = serverOrNull {
                service.getSongsByGenre(genre, count, newOffset).getChildren()
            }.orEmpty()
            currentListIsSortable = false
            updateList(
                unifiedLibrary.withSdGenre(genre, server, count, append),
                append
            )

            // Update current offset
            loadedUntil = newOffset
        }
    }

    /** Every song in the library, one page at a time. */
    suspend fun getSongs(append: Boolean) {
        val shown = if (append) currentList.value.orEmpty() else emptyList()
        val offset = if (append) loadedUntil + SONGS_PAGE else 0
        showHeader = false
        withContext(Dispatchers.IO) {
            // Server unreachable: the local songs still show (serverOrNull).
            val page = serverOrNull {
                musicServiceFactory.getMusicService().getSongs(SONGS_PAGE, offset).getChildren()
            }
            val songs = page.orEmpty()
            currentListIsSortable = false
            updateList(
                if (songs.size < SONGS_PAGE) unifiedLibrary.withSdSongs(shown, songs) else songs,
                append
            )
            // A page that failed is asked for again on the next scroll.
            if (page != null) loadedUntil = offset
        }
    }

    suspend fun getMix(mix: Mix, fresh: Boolean) {
        val songs = withContext(Dispatchers.IO) { mixes.load(mix, fresh) }
        currentListIsSortable = false
        updateList(songs)
    }

    suspend fun getStarred() {
        withContext(Dispatchers.IO) {
            val service = musicServiceFactory.getMusicService()
            // Server unreachable: the tracks starred on this device still show (serverOrNull).
            val server = serverOrNull {
                if (activeServerProvider.shouldUseId3Tags()) {
                    Util.getSongsFromSearchResult(service.getStarred2())
                } else {
                    Util.getSongsFromSearchResult(service.getStarred())
                }.getChildren()
            }.orEmpty()
            currentListIsSortable = false
            updateList(unifiedLibrary.withSdStarred(server))
        }
    }

    suspend fun getVideos(refresh: Boolean) {
        showHeader = false

        withContext(Dispatchers.IO) {
            val service = musicServiceFactory.getMusicService()
            val videos = service.getVideos(refresh)
            if (videos != null) {
                currentListIsSortable = false
                updateList(videos)
            }
        }
    }

    suspend fun getRandom(size: Int, append: Boolean) {
        withContext(Dispatchers.IO) {
            val service = musicServiceFactory.getMusicService()
            // Server unreachable: random local tracks still show (serverOrNull).
            val server = serverOrNull { service.getRandomSongs(size).getChildren() }.orEmpty()
            currentListIsSortable = false
            updateList(unifiedLibrary.withSdRandom(server, size), append)
        }
    }

    /** What the page shows beside the songs, when Disctop put them together. */
    internal var made: MadeListPage? = null
        private set

    suspend fun getPlaylist(playlistId: String, playlistName: String) {
        withContext(Dispatchers.IO) {
            if (isOverlayPlaylistId(playlistId)) {
                // Stored on this device: never ask the server for it.
                currentListIsSortable = false
                updateList(overlayPlaylists.tracks(playlistId))
                return@withContext
            }
            if (isLocalPlaylistId(playlistId)) {
                currentListIsSortable = false
                made = localPlaylists.made(playlistId)?.let {
                    MadeListPage(it, localPlaylists.picture(playlistId, COVER_PX))
                }
                updateList(made?.songs ?: localPlaylists.tracks(playlistId))
                return@withContext
            }
            val service = musicServiceFactory.getMusicService()
            val musicDirectory = service.getPlaylist(playlistId, playlistName)
            currentListIsSortable = false
            updateList(musicDirectory)
        }
    }

    suspend fun getPodcastEpisodes(podcastChannelId: String) {
        withContext(Dispatchers.IO) {
            val service = musicServiceFactory.getMusicService()
            val musicDirectory = service.getPodcastEpisodes(podcastChannelId)
            if (musicDirectory != null) {
                currentListIsSortable = false
                updateList(musicDirectory)
            }
        }
    }

    suspend fun getShare(shareId: String) {
        withContext(Dispatchers.IO) {
            val service = musicServiceFactory.getMusicService()
            val musicDirectory = MusicDirectory()

            val shares = service.getShares(true)

            for (share in shares) {
                if (share.id == shareId) {
                    for (entry in share.getEntries()) {
                        musicDirectory.add(entry)
                    }
                    break
                }
            }
            currentListIsSortable = false
            updateList(musicDirectory)
        }
    }

    suspend fun getBookmarks() {
        withContext(Dispatchers.IO) {
            val service = musicServiceFactory.getMusicService()
            val musicDirectory = Util.getSongsFromBookmarks(service.getBookmarks())
            currentListIsSortable = false
            updateList(musicDirectory)
        }
    }

    private fun updateList(root: MusicDirectory, append: Boolean = false) =
        updateList(root.getChildren(), append)

    private fun updateList(children: List<MusicDirectory.Child>, append: Boolean = false) {
        val newList = if (append) {
            // Prevent duplicates.
            (currentList.value!! + children).distinctBy { it.id }
        } else {
            children
        }

        currentList.postValue(newList)
    }

    @Synchronized
    fun calculateButtonState(selection: List<Track>, onComplete: (ButtonStates) -> Unit) {
        val enabled = selection.isNotEmpty()
        var unpinEnabled = false
        var deleteEnabled = false
        var downloadEnabled = false
        var pinnedCount = 0

        viewModelScope.launch(Dispatchers.IO) {
            for (song in selection) {
                when (downloadManager.getDownloadState(song)) {
                    DownloadState.DONE -> {
                        deleteEnabled = true
                    }

                    DownloadState.PINNED -> {
                        deleteEnabled = true
                        pinnedCount++
                        unpinEnabled = true
                    }

                    DownloadState.IDLE, DownloadState.FAILED -> {
                        downloadEnabled = true
                    }

                    else -> {}
                }
            }
        }.invokeOnCompletion {
            val pinEnabled = selection.size > pinnedCount

            onComplete(
                ButtonStates(
                    all = enabled,
                    pin = pinEnabled,
                    unpin = unpinEnabled,
                    delete = deleteEnabled,
                    download = downloadEnabled
                )
            )
        }
    }

    companion object {
        private const val COVER_PX = 640

        data class ButtonStates(
            val all: Boolean,
            val pin: Boolean,
            val unpin: Boolean,
            val delete: Boolean,
            val download: Boolean
        )
    }
}
