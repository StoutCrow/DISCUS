/*
 * AlbumListModel.kt
 * Copyright (C) 2009-2022 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.content.Context
import androidx.lifecycle.MutableLiveData
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.data.isSdCardId
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Genre
import org.moire.ultrasonic.service.CachedMusicService
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.view.SortOrder

class AlbumListModel(
    applicationContext: Context,
    activeServerProvider: ActiveServerProvider,
    musicServiceFactory: MusicServiceFactory,
    communicationError: CommunicationError,
    private val unifiedLibrary: UnifiedLibraryRepository
) : GenericListModel(
    applicationContext,
    activeServerProvider,
    musicServiceFactory,
    communicationError
) {

    val list: MutableLiveData<List<Album>> = MutableLiveData()

    /**
     * Set when a load requires the user to pick a genre; the observing fragment
     * displays the selection dialog. Empty means no selection is needed.
     */
    val genreSelectionRequest: MutableLiveData<List<String>> = MutableLiveData()

    private var lastType: AlbumListType? = null
    private var loadedUntil: Int = 0

    /**
     * Central entry point for loading the album list: launches on the ViewModel scope and
     * owns the branching between albums of an artist, genre selection and plain album lists.
     */
    @Suppress("LongParameterList")
    fun fetchAlbums(
        byArtist: Boolean,
        artistId: String?,
        artistName: String?,
        orderType: SortOrder?,
        fallbackListType: AlbumListType,
        size: Int,
        offset: Int,
        refresh: Boolean,
        append: Boolean,
        selectedGenre: String?,
        newSortOrderChosen: Boolean = false
    ) {
        launchWithLoadingIndicator {
            if (byArtist) {
                getAlbumsOfArtist(artistId!!, artistName)
            } else if (orderType == SortOrder.BY_GENRE) {
                fetchAlbumsByGenre(
                    refresh = refresh,
                    append = append,
                    size = size,
                    offset = offset,
                    selectedGenre = selectedGenre,
                    newSortOrderChosen = newSortOrderChosen
                )
            } else {
                getAlbums(
                    albumListType = orderType?.mapToAlbumListType() ?: fallbackListType,
                    size = size,
                    offset = offset,
                    append = append,
                    refresh = refresh or append
                )
            }
        }
    }

    @Suppress("LongParameterList")
    private suspend fun fetchAlbumsByGenre(
        refresh: Boolean,
        append: Boolean,
        size: Int,
        offset: Int,
        selectedGenre: String?,
        newSortOrderChosen: Boolean
    ) {
        if (selectedGenre != null && !newSortOrderChosen) {
            getAlbums(
                albumListType = AlbumListType.BY_GENRE,
                size = size,
                offset = offset,
                append = append,
                refresh = refresh or append,
                genre = selectedGenre
            )
            return
        }
        // Server genres plus the genres of the SD-card files.
        val genres = withContext(Dispatchers.IO) {
            unifiedLibrary.withSdGenres(getGenres(true).map { it.name })
        }
        if (genres.isEmpty()) {
            // Nothing to pick from: show the newest albums instead of a blank list.
            getAlbums(
                albumListType = AlbumListType.NEWEST,
                size = size,
                offset = offset,
                append = append,
                refresh = refresh or append
            )
            return
        }
        genreSelectionRequest.postValue(genres)
    }

    suspend fun getAlbumsOfArtist(id: String, name: String?) {
        withContext(Dispatchers.IO) {
            if (isSdCardId(id)) {
                list.postValue(unifiedLibrary.directory(id)?.getAlbums().orEmpty())
                return@withContext
            }
            val service = musicServiceFactory.getMusicService()
            // Render the Room cache first, then replace it with a fresh server response.
            // Keeping this independent of `refresh` also makes manual refreshes responsive.
            list.postValue(
                unifiedLibrary.withSdAlbumsOfArtist(
                    name,
                    service.getAlbumsOfArtist(id, name, false)
                )
            )
            if (!activeServerProvider.isOffline()) {
                list.postValue(
                    unifiedLibrary.withSdAlbumsOfArtist(
                        name,
                        service.getAlbumsOfArtist(id, name, true)
                    )
                )
            }
        }
    }

    suspend fun getAlbums(
        albumListType: AlbumListType,
        size: Int = 0,
        offset: Int = 0,
        append: Boolean = false,
        refresh: Boolean,
        genre: String? = null
    ) {
        // Don't reload the data if navigating back to the view that was active before.
        // This way, we keep the scroll position
        if (!refresh && list.value?.isEmpty() == false && albumListType == lastType) {
            return
        }
        lastType = albumListType

        withContext(Dispatchers.IO) {
            val service = musicServiceFactory.getMusicService()
            val effectiveOffset = if (append) offset + size + loadedUntil else offset
            val musicFolderId = if (showSelectFolderHeader()) {
                activeServerProvider.getActiveServer().musicFolderId
            } else {
                null
            }

            // If we are refreshing the random list, we want to avoid items moving across the screen,
            // by clearing the list first
            if (refresh && !append && albumListType == AlbumListType.RANDOM) {
                list.postValue(listOf())
            }

            // Server unreachable: the local albums still show (serverOrNull).
            val musicDirectory = serverOrNull {
                getAlbumList(service, albumListType, size, effectiveOffset, genre, musicFolderId)
            }.orEmpty()

            currentListIsSortable = isCollectionSortable(albumListType)
            postAlbumList(withSdAlbums(albumListType, genre, append, size, musicDirectory), append)

            // CachedMusicService returns Room data for the initial request. Revalidate it without
            // clearing the visible list, so a slow server only replaces already-visible content.
            if (!activeServerProvider.isOffline() && !append) {
                // A failed revalidation keeps what is already shown.
                serverOrNull {
                    refreshAlbumList(
                        service,
                        albumListType,
                        size,
                        effectiveOffset,
                        genre,
                        musicFolderId
                    )
                }?.let { list.postValue(withSdAlbums(albumListType, genre, append, size, it)) }
            }

            loadedUntil = effectiveOffset
        }
    }

    @Suppress("LongParameterList")
    private fun getAlbumList(
        service: MusicService,
        albumListType: AlbumListType,
        size: Int,
        offset: Int,
        genre: String?,
        musicFolderId: String?
    ): List<Album> = if (activeServerProvider.shouldUseId3Tags()) {
        service.getAlbumList2(albumListType, size, offset, genre, musicFolderId)
    } else {
        service.getAlbumList(albumListType, size, offset, musicFolderId)
    }

    // The SD-card albums join every list type on its first page, so a local-only library never
    // shows an empty list; what each type shows is decided in UnifiedLibraryRepository.
    private fun withSdAlbums(
        type: AlbumListType,
        genre: String?,
        append: Boolean,
        size: Int,
        server: List<Album>
    ): List<Album> = if (append) server else unifiedLibrary.withSdAlbums(server, type, genre, size)

    private fun postAlbumList(musicDirectory: List<Album>, append: Boolean) {
        val currentAlbums = list.value
        if (append && currentAlbums != null) {
            list.postValue(currentAlbums + musicDirectory)
        } else {
            list.postValue(musicDirectory)
        }
    }

    @Suppress("LongParameterList")
    private fun refreshAlbumList(
        service: MusicService,
        albumListType: AlbumListType,
        size: Int,
        offset: Int,
        genre: String?,
        musicFolderId: String?
    ): List<Album> = if (activeServerProvider.shouldUseId3Tags()) {
        (service as? CachedMusicService)?.refreshAlbumList2(
            albumListType,
            size,
            offset,
            genre,
            musicFolderId
        ) ?: service.getAlbumList2(albumListType, size, offset, genre, musicFolderId)
    } else {
        (service as? CachedMusicService)?.refreshAlbumList(
            albumListType,
            size,
            offset,
            musicFolderId
        ) ?: service.getAlbumList(albumListType, size, offset, musicFolderId)
    }

    suspend fun getGenres(refresh: Boolean): List<Genre> = withContext(Dispatchers.IO) {
        val musicService = musicServiceFactory.getMusicService()
        musicService.getGenres(refresh)
    }

    fun sortListByOrder(order: SortOrder) {
        val newList = when (order.mapToAlbumListType()) {
            AlbumListType.BY_YEAR -> {
                list.value?.sortedBy {
                    it.year
                }
            }

            else -> {
                list.value?.sortedBy {
                    it.name
                }
            }
        }

        newList?.let {
            list.postValue(it)
        }
    }

    override fun showSelectFolderHeader(): Boolean {
        val isAlphabetical = (lastType == AlbumListType.SORTED_BY_NAME) ||
            (lastType == AlbumListType.SORTED_BY_ARTIST)

        return !isOffline() && !activeServerProvider.shouldUseId3Tags() && isAlphabetical
    }

    private fun isCollectionSortable(albumListType: AlbumListType): Boolean = when (albumListType) {
        AlbumListType.RANDOM -> false
        AlbumListType.NEWEST -> false
        AlbumListType.HIGHEST -> false
        AlbumListType.FREQUENT -> false
        AlbumListType.RECENT -> false
        else -> true
    }
}

/**
 * Maps the user-facing sort order to the Subsonic album list type.
 * Lives with the model, which is the sole consumer of the mapping.
 */
private fun SortOrder.mapToAlbumListType(): AlbumListType = when (this) {
    SortOrder.RANDOM -> AlbumListType.RANDOM
    SortOrder.NEWEST -> AlbumListType.NEWEST
    SortOrder.HIGHEST -> AlbumListType.HIGHEST
    SortOrder.FREQUENT -> AlbumListType.FREQUENT
    SortOrder.RECENT -> AlbumListType.RECENT
    SortOrder.BY_NAME -> AlbumListType.SORTED_BY_NAME
    SortOrder.BY_ARTIST -> AlbumListType.SORTED_BY_ARTIST
    SortOrder.BY_GENRE -> AlbumListType.BY_GENRE
    SortOrder.STARRED -> AlbumListType.STARRED
    SortOrder.BY_YEAR -> AlbumListType.BY_YEAR
}

/**
 * Rules for the genre picker of the Albums list, kept free of Android so they can be tested.
 */
object GenrePicker {
    /**
     * The picker may only open while "By genre" is the active sort.
     * A request that arrives later (the model outlives the view, so the last request is
     * delivered again whenever the view is rebuilt) must not reopen it.
     */
    fun shouldShow(order: SortOrder?, genres: List<String>): Boolean =
        order == SortOrder.BY_GENRE && genres.isNotEmpty()

    /** The sort to fall back to when the picker is dismissed without a choice. */
    fun fallbackOrder(supported: List<SortOrder>): SortOrder? =
        supported.firstOrNull { it != SortOrder.BY_GENRE }
}
