/*
 * DiscListModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.content.Context
import android.net.Uri
import androidx.lifecycle.LiveData
import androidx.lifecycle.asLiveData
import androidx.lifecycle.viewModelScope
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.adapters.DiscItem
import org.moire.ultrasonic.air.AirPlayer
import org.moire.ultrasonic.air.AudioBooks
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.discs.Belongings
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscDetails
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
import org.moire.ultrasonic.service.PlayHistory
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.util.SongText

/** Where the Discs page has its things from. */
@Suppress("LongParameterList") // Koin fills them in
class DiscSources(
    val shelf: DiscShelf,
    val titles: TitleShelf,
    val albums: LibraryAlbums,
    val posters: Posters,
    val books: OpenLibrary,
    val belongings: Belongings,
    val details: DiscDetails,
    val audio: AudioBooks,
    val player: AirPlayer,
    val history: PlayHistory? = null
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
        ShelfRows(applicationContext.resources, { sources.details.state.value }) {
            HistorySharing.folder.isNotEmpty()
        }
    private val library = MutableStateFlow<LibraryAlbums.All?>(null)
    private val choices = MutableStateFlow(ShelfChoice())

    val albums get() = library.value?.albums.orEmpty()
    val choice get() = choices.value
    val posters get() = sources.posters
    val books get() = sources.books
    val belongings get() = sources.belongings.state.value
    val player get() = sources.player
    val titleState get() = sources.titles.state.value

    val page: LiveData<List<Identifiable>> by lazy {
        // The rows read the details and photos themselves; they only have to be made anew.
        val todayCutoff = System.currentTimeMillis() - TimeUnit.DAYS.toMillis(1)
        val pulledToday = sources.history?.since(todayCutoff)?.map { plays ->
            plays.flatMap { play ->
                listOfNotNull(
                    play.albumId,
                    play.album?.let { Disc.keyOf(play.artist, it) }
                )
            }.toSet()
        } ?: flowOf(emptySet())
        val music = combine(
            sources.shelf.state,
            library,
            sources.details.state,
            pulledToday
        ) { discs, all, _, pulled ->
            Triple(discs, all, pulled)
        }
        val titles = sources.titles.state.combine(sources.posters.state, ::Pair)
        combine(
            choices,
            music,
            titles,
            sources.belongings.state,
            sources.audio.state
        ) { choice, (discs, albums, pulled), (state, posters), belongings, audio ->
            choice.kind?.let {
                rows.titles(
                    it,
                    state,
                    posters,
                    choice,
                    belongings,
                    audio.takeIf {
                        sources.audio.hasFolder
                    }
                )
            }
                ?: rows.music(discs, albums, choice, belongings, pulled)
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
            if (kind == TitleKind.BOOK) withContext(Dispatchers.IO) { sources.audio.refresh() }
        }
        if (kind != TitleKind.MOVIE) return
        viewModelScope.launch {
            sources.titles.state.map { it.titles }.distinctUntilChanged()
                .collectLatest(sources.posters::fill)
        }
    }

    /** The folder with the audiobooks of this phone. */
    fun useAudio(tree: Uri) {
        viewModelScope.launch(Dispatchers.IO) { sources.audio.use(tree) }
    }

    fun pick(new: ShelfChoice) {
        choices.value = new
        ShelfChoice.save(new)
    }

    /** One to fill in, on what was added last: the next one is often on the same. */
    fun blank(kind: TitleKind): Title {
        val last = sources.titles.state.value.titles.filter { it.kind.shelf == kind.shelf }
            .maxByOrNull { it.addedAt }
        val isSecond = choice.part == ShelfPart.SECOND
        val format = last?.format ?: kind.shelfFormats.keys.firstOrNull().orEmpty()
        return Title(
            last?.kind ?: kind.withFormat(format),
            format,
            "",
            isTv = kind == TitleKind.MOVIE && isSecond,
            isComic = kind == TitleKind.BOOK && isSecond
        )
    }

    /** Those that are offered, and the ones the user typed. */
    fun formatsOf(kind: TitleKind): List<String> {
        val used = sources.titles.state.value.titles.filter { it.kind.shelf == kind.shelf }
            .sortedByDescending { it.changedAt }.map { it.formatName }
        return (kind.shelfFormats.values + used).distinctBy(::normed)
    }

    fun owned(kind: TitleKind, code: String) = sources.titles.state.value.titles.find {
        it.kind.shelf == kind.shelf && it.barcode == code
    }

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
        sources.details.refresh(sources.titles.state.value.titles.mapNotNull { it.photo })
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
            if (!isWish) {
                sources.belongings.move(listOf(Thing.of(old) to Thing.of(new)))
                sources.details.move(old, new)
            }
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

    /** Owned discs in the collection whose extended credits match [credit]. */
    fun discsSharingCredit(credit: String): List<DiscItem> {
        val target = normed(credit)
        if (target.isEmpty()) return emptyList()
        val shelf = sources.shelf.state.value
        val ownedByKey = shelf.owned.groupBy { it.albumKey }
        val wantedByKey = shelf.wanted.groupBy { it.albumKey }
        val extras = sources.details.state.value
        val belongings = sources.belongings.state.value
        val albumsByKey = albums.associateBy { Disc.keyOf(it.artist, it.title.orEmpty()) }
        val libraryWhole = library.value?.isWhole == true
        return shelf.owned.mapNotNull { disc ->
            val detail = extras.of(disc) ?: return@mapNotNull null
            if (!detail.matchesCredit(target)) return@mapNotNull null
            val album = albumsByKey[disc.albumKey]
            DiscItem(
                disc = disc.copy(year = disc.year ?: SongText.year(album?.year)),
                album = album,
                owned = ownedByKey[disc.albumKey].orEmpty().map { it.format },
                wanted = wantedByKey[disc.albumKey].orEmpty().map { it.format },
                isMissing = album == null && libraryWhole,
                lentTo = belongings.loan(Thing.of(disc))?.who,
                detail = detail,
                photo = extras.photo(detail.photo)
            )
        }.sortedWith(compareBy(String.CASE_INSENSITIVE_ORDER) { it.disc.album })
    }
}
