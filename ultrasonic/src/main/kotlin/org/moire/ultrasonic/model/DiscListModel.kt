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
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.discs.Belongings
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.discs.OpenLibrary
import org.moire.ultrasonic.discs.Posters
import org.moire.ultrasonic.discs.ShelfChoice
import org.moire.ultrasonic.discs.ShelfPart
import org.moire.ultrasonic.discs.Thing
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleShelf
import org.moire.ultrasonic.discs.normed
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.util.CommunicationError

/** Where the Discs page has its things from. */
class DiscSources(
    val shelf: DiscShelf,
    val titles: TitleShelf,
    val albums: LibraryAlbums,
    val posters: Posters,
    val books: OpenLibrary,
    val belongings: Belongings
)

/** One shelf of the Collection: the user's albums as discs, or their movies, or games. */
class DiscListModel(
    applicationContext: Context,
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
    private val rows =
        ShelfRows(applicationContext.resources) { HistorySharing.folder.isNotEmpty() }
    private val library = MutableStateFlow<LibraryAlbums.All?>(null)
    private val choices = MutableStateFlow(ShelfChoice())

    val albums get() = library.value?.albums.orEmpty()
    val choice get() = choices.value
    val posters get() = sources.posters
    val books get() = sources.books
    val belongings get() = sources.belongings.state.value

    val page: LiveData<List<Identifiable>> by lazy {
        val music = sources.shelf.state.combine(library, ::Pair)
        val titles = sources.titles.state.combine(sources.posters.state, ::Pair)
        combine(
            choices,
            music,
            titles,
            sources.belongings.state
        ) { choice, (discs, albums), (state, posters), belongings ->
            choice.kind?.let { rows.titles(it, state, posters, choice, belongings) }
                ?: rows.music(discs, albums, choice, belongings)
        }.flowOn(Dispatchers.Default).asLiveData()
    }

    private var isStarted = false

    /** Says which shelf it is; the first time, that is loaded. */
    fun start(kind: TitleKind?) {
        if (isStarted) return
        isStarted = true
        choices.value = ShelfChoice.load(kind)
        viewModelScope.launch {
            withContext(Dispatchers.IO) { refreshAll() }
            if (kind == null) library.value = sources.albums.all()
        }
        if (kind != TitleKind.MOVIE) return
        viewModelScope.launch {
            sources.titles.state.map { it.titles }.distinctUntilChanged()
                .collectLatest(sources.posters::fill)
        }
    }

    fun pick(new: ShelfChoice) {
        choices.value = new
        ShelfChoice.save(new)
    }

    /** One to fill in, on what was added last: the next one is often on the same. */
    fun blank(kind: TitleKind): Title {
        val last = sources.titles.state.value.titles.filter { it.kind == kind }
            .maxByOrNull { it.addedAt }
        val isSecond = choice.part == ShelfPart.SECOND
        return Title(
            kind,
            last?.format ?: kind.formats.keys.firstOrNull().orEmpty(),
            "",
            isTv = kind == TitleKind.MOVIE && isSecond,
            isComic = kind == TitleKind.BOOK && isSecond
        )
    }

    /** Those that are offered, and the ones the user typed. */
    fun formatsOf(kind: TitleKind): List<String> {
        val used = sources.titles.state.value.titles.filter { it.kind == kind }
            .sortedByDescending { it.changedAt }.map { it.formatName }
        return (kind.formats.values + used).distinctBy(::normed)
    }

    fun owned(kind: TitleKind, code: String) =
        sources.titles.state.value.titles.find { it.kind == kind && it.barcode == code }

    /** The user asked for it: the albums anew as well. */
    override fun load(
        isOffline: Boolean,
        useId3Tags: Boolean,
        musicService: MusicService,
        refresh: Boolean
    ) {
        refreshAll()
        if (choice.kind == null) {
            viewModelScope.launch { library.value = sources.albums.all() }
        }
    }

    private fun refreshAll() {
        sources.shelf.refresh()
        sources.titles.refresh()
        sources.belongings.refresh()
    }

    /** What the other devices changed meanwhile. */
    fun look() = launchWithErrorHandler {
        withContext(Dispatchers.IO) { refreshAll() }
        sources.posters.fill(sources.titles.state.value.titles)
    }

    fun changeTitles(block: TitleShelf.() -> Unit) = launchWithErrorHandler {
        withContext(Dispatchers.IO) { sources.titles.block() }
    }

    fun changeBelongings(block: Belongings.() -> Unit) = launchWithErrorHandler {
        withContext(Dispatchers.IO) { sources.belongings.block() }
    }

    /** With its loan and its price. */
    fun correct(old: Title, new: Title) = launchWithErrorHandler {
        withContext(Dispatchers.IO) {
            sources.titles.correct(old, new)
            sources.belongings.move(listOf(Thing.of(old) to Thing.of(new)))
        }
    }

    fun correct(old: Disc, new: Disc, isWish: Boolean) = launchWithErrorHandler {
        withContext(Dispatchers.IO) {
            sources.shelf.correct(old, new, isWish)
            if (!isWish) sources.belongings.move(listOf(Thing.of(old) to Thing.of(new)))
        }
    }

    fun rename(collection: String, name: String) = launchWithErrorHandler {
        withContext(Dispatchers.IO) {
            val all = sources.titles.state.value.titles.filter {
                it.kind == TitleKind.ITEM && normed(it.format) == normed(collection)
            }
            sources.titles.rename(collection, name)
            sources.belongings.move(
                all.map { Thing.of(it) to Thing.of(it.copy(format = name)) }
            )
        }
    }

    fun change(block: DiscShelf.() -> Unit) = launchWithErrorHandler {
        withContext(Dispatchers.IO) { sources.shelf.block() }
    }
}
