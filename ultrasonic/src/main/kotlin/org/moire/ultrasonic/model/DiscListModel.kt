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
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.DiscRowBinder.Row
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.adapters.PosterRow
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.adapters.Shelves
import org.moire.ultrasonic.adapters.TitleRow
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.discs.Posters
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleShelf
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.util.CommunicationError

/** What the discs need besides what every list does. */
class DiscSources(
    val shelf: DiscShelf,
    val titles: TitleShelf,
    val albums: LibraryAlbums,
    val posters: Posters
)

/** The Discs page: the music that is owned, then what is wanted; or the movies, or the games. */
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

    /** Which shelf is shown; music without one. */
    val shown = MutableStateFlow<TitleKind?>(null)

    /** Of movies and shows: only the shows, only the movies, or both. */
    val tv = MutableStateFlow<Boolean?>(null)

    val page: LiveData<List<Identifiable>> by lazy {
        val music = sources.shelf.state.combine(albums, ::rows)
        val titles = sources.titles.state.combine(sources.posters.state, ::Pair)
        combine(shown, tv, music, titles) { kind, isTv, discs, (state, posters) ->
            if (kind == null) listOf(Shelves(null)) + discs else rows(kind, state, isTv, posters)
        }.asLiveData()
    }

    /** One to fill in, on what was added last: the next one is often on the same. */
    fun blank(kind: TitleKind): Title {
        val last = sources.titles.state.value.titles.filter { it.kind == kind }
            .maxByOrNull { it.addedAt }
        val isTv = kind == TitleKind.MOVIE && tv.value == true
        return Title(kind, last?.format ?: kind.formats.keys.first(), "", isTv = isTv)
    }

    init {
        viewModelScope.launch {
            withContext(Dispatchers.IO) { refreshAll() }
            albums.value = sources.albums.load(AlbumListType.SORTED_BY_NAME, ALBUMS)
        }
        viewModelScope.launch {
            sources.titles.state.map { it.titles }.distinctUntilChanged()
                .collectLatest(sources.posters::fill)
        }
    }

    override fun load(
        isOffline: Boolean,
        useId3Tags: Boolean,
        musicService: MusicService,
        refresh: Boolean
    ) = refreshAll()

    private fun refreshAll() {
        sources.shelf.refresh()
        sources.titles.refresh()
    }

    /** What the other devices changed meanwhile. */
    fun look() = launchWithErrorHandler {
        withContext(Dispatchers.IO) { refreshAll() }
        sources.posters.fill(sources.titles.state.value.titles)
    }

    val posters get() = sources.posters

    fun changeTitles(block: TitleShelf.() -> Unit) = launchWithErrorHandler {
        withContext(Dispatchers.IO) { sources.titles.block() }
    }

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

    private fun rows(
        kind: TitleKind,
        state: TitleShelf.State,
        isTv: Boolean?,
        posters: Posters.State
    ): List<Identifiable> {
        val all = state.titles.filter { it.kind == kind }
        val hasBoth = all.distinctBy { it.isTv }.size > 1
        val titles = if (hasBoth && isTv != null) all.filter { it.isTv == isTv } else all
        val top = Shelves(kind, hasBoth, isTv)
        val isMovie = kind == TitleKind.MOVIE
        val resources = applicationContext.resources
        val count = if (isMovie) R.plurals.n_movies else R.plurals.n_games
        val none = if (isMovie) R.string.title_no_movies else R.string.title_no_games
        val details = listOfNotNull(
            if (titles.isEmpty()) {
                applicationContext.getString(none)
            } else {
                resources.getQuantityString(count, titles.size, titles.size)
            },
            applicationContext.getString(R.string.disc_not_shared)
                .takeIf { HistorySharing.folder.isEmpty() }
        ).joinToString("\n")
        val hasPosters = isMovie && posters.pictures != null
        val credit = PosterRow(hasPosters).takeIf { isMovie && posters.isRead && all.isNotEmpty() }
        val section = Section(R.string.disc_owned_title, details, R.string.title_add)
        val owned = listOfNotNull(top, section, credit) + titles.map {
            TitleRow.Owned(it, state.book.factsOf(it.named), hasPosters, posters.of(it))
        }
        val steam = state.steam
        if (isMovie || steam.isEmpty()) return owned
        val games = resources.getQuantityString(R.plurals.n_games, steam.size, steam.size)
        return owned + Section(R.string.title_steam, games, null) +
            steam.map { TitleRow.Steam(it, state.book.factsOf(it.named)) }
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
