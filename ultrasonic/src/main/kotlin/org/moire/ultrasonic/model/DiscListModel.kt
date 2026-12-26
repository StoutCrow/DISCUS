/*
 * DiscListModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.content.Context
import androidx.lifecycle.LiveData
import androidx.lifecycle.asLiveData
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.DiscRowBinder.Row
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.util.CommunicationError

/** What the discs need besides what every list does. */
class DiscSources(val shelf: DiscShelf, val albums: LibraryAlbums)

/** The Discs page: what is owned, then what is wanted. */
class DiscListModel(
    private val applicationContext: Context,
    activeServerProvider: ActiveServerProvider,
    musicServiceFactory: MusicServiceFactory,
    communicationError: CommunicationError,
    private val sources: DiscSources
) : GenericListModel(
    applicationContext,
    activeServerProvider,
    musicServiceFactory,
    communicationError
) {
    // shortcut: a disc of an album after the first 500 by name shows no cover and opens its menu
    val albums = MutableStateFlow<List<Album>>(emptyList())

    val page: LiveData<List<Identifiable>> by lazy {
        sources.shelf.state.combine(albums, ::rows).asLiveData()
    }

    init {
        viewModelScope.launch {
            withContext(Dispatchers.IO) { sources.shelf.refresh() }
            albums.value = sources.albums.load(AlbumListType.SORTED_BY_NAME, ALBUMS)
        }
    }

    override fun load(
        isOffline: Boolean,
        useId3Tags: Boolean,
        musicService: MusicService,
        refresh: Boolean
    ) = sources.shelf.refresh()

    fun change(block: DiscShelf.() -> Unit) = launchWithErrorHandler {
        withContext(Dispatchers.IO) { sources.shelf.block() }
    }

    private fun rows(state: DiscShelf.State, albums: List<Album>): List<Identifiable> {
        val known = albums.associateBy { Disc.keyOf(it.artist, it.title.orEmpty()) }
        fun rows(discs: List<Disc>, wanted: Boolean) =
            discs.map { Row(it, wanted, known[it.albumKey]) }
        val shared = applicationContext.getString(R.string.disc_not_shared)
            .takeIf { HistorySharing.folder.isEmpty() }
        val owned = counts(state.owned) ?: applicationContext.getString(R.string.disc_none_owned)
        val wanted =
            counts(state.wanted) ?: applicationContext.getString(R.string.disc_none_wanted)
        val details = listOfNotNull(owned, shared).joinToString("\n")
        return listOf(Section(R.string.disc_owned_title, details, R.string.scan_title)) +
            rows(state.owned, wanted = false) +
            Section(R.string.disc_wanted_title, wanted, null) +
            rows(state.wanted, wanted = true)
    }

    /** Such as "12 records" and "30 CDs" beside each other; null for none. */
    private fun counts(discs: List<Disc>): String? {
        if (discs.isEmpty()) return null
        val parts = DiscFormat.entries.mapNotNull { format ->
            discs.count { it.format == format }.takeIf { it > 0 }?.let {
                applicationContext.resources.getQuantityString(format.count, it, it)
            }
        }
        return parts.joinToString(PageHeader.SEPARATOR)
    }

    private companion object {
        const val ALBUMS = 500
    }
}
