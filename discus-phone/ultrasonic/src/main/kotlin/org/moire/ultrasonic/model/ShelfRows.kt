/*
 * ShelfRows.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.content.res.Resources
import androidx.annotation.StringRes
import java.text.Collator
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.DiscItem
import org.moire.ultrasonic.adapters.PosterRow
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.adapters.ShelfControls
import org.moire.ultrasonic.adapters.ShelfFront
import org.moire.ultrasonic.adapters.ShelfHeading
import org.moire.ultrasonic.adapters.ShelfSpine
import org.moire.ultrasonic.adapters.ShelfThing
import org.moire.ultrasonic.adapters.TitleRow
import org.moire.ultrasonic.air.AudioBook
import org.moire.ultrasonic.discs.Belongings
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.discs.KindText
import org.moire.ultrasonic.discs.Posters
import org.moire.ultrasonic.discs.ProgressState
import org.moire.ultrasonic.discs.ShelfChoice
import org.moire.ultrasonic.discs.ShelfExtras
import org.moire.ultrasonic.discs.ShelfLook
import org.moire.ultrasonic.discs.ShelfOrder
import org.moire.ultrasonic.discs.ShelfPart
import org.moire.ultrasonic.discs.ShelfShow
import org.moire.ultrasonic.discs.ShelfSort
import org.moire.ultrasonic.discs.Thing
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleShelf
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.discs.normed
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.imageloader.WebPicture
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.util.SongText

/** Makes the rows of the Discs page from what is known and what the user picked. */
class ShelfRows(
    private val resources: Resources,
    private val extras: () -> ShelfExtras = { ShelfExtras() },
    private val isShared: () -> Boolean
) {
    private val byName =
        compareBy<ShelfThing, String>(Collator.getInstance()) { it.name }.thenBy { it.id }

    /** [library] is null while it is being loaded. */
    fun music(
        state: DiscShelf.State,
        library: LibraryAlbums.All?,
        choice: ShelfChoice,
        belongings: Belongings.State = Belongings.State(),
        pulledToday: Set<String> = emptySet()
    ): List<Identifiable> {
        val allItems = discs(state, library, choice).sortedWith(byName)
            .map { with(it, extras(), belongings, pulledToday) }
        val hasLoans = allItems.any { it.lentTo != null }
        val items = if (choice.lentOnly) allItems.filter { it.lentTo != null } else allItems
        val parts = when (choice.order) {
            ShelfSort.YEAR -> byYear(items) { it.disc.year }

            ShelfSort.GROUP -> ShelfOrder.byGroup(items, text(R.string.shelf_no_genre)) {
                it.album?.genre
            }

            else -> listOf(null to items)
        }
        val title = when (choice.show) {
            ShelfShow.ALL -> R.string.shelf_all_albums
            ShelfShow.MINE -> R.string.disc_owned_title
            ShelfShow.WISHES -> R.string.disc_wanted_title
        }
        val about = lines(about(state, library, choice), notShared())
        return listOf(
            ShelfControls(choice, hasLoans = hasLoans),
            Section(title, about, R.string.scan_title)
        ) +
            shown(parts, choice.seen)
    }

    private fun with(
        item: DiscItem,
        extras: ShelfExtras,
        belongings: Belongings.State,
        pulledToday: Set<String>
    ): DiscItem {
        val detail = extras.of(item.disc)?.takeIf { item.isOwned }
        val isPulled = (item.album?.id != null && item.album.id in pulledToday) ||
            item.disc.albumKey in pulledToday
        return item.copy(
            lentTo = belongings.loan(Thing.of(item.disc))?.who,
            detail = detail,
            photo = extras.photo(detail?.photo),
            isPulledToday = isPulled
        )
    }

    private fun discs(
        state: DiscShelf.State,
        library: LibraryAlbums.All?,
        choice: ShelfChoice
    ): List<DiscItem> {
        val owned = state.owned.groupBy { it.albumKey }
        val wanted = state.wanted.groupBy { it.albumKey }
        fun item(disc: Disc, album: Album?) = DiscItem(
            disc,
            album,
            owned[disc.albumKey].orEmpty().map { it.format },
            wanted[disc.albumKey].orEmpty().map { it.format },
            isMissing = album == null && library?.isWhole == true
        )
        fun isPicked(disc: Disc) = choice.format == null || disc.format == choice.format

        val mine = (if (choice.show == ShelfShow.WISHES) wanted else owned)
            .mapValues { (_, discs) -> discs.filter(::isPicked) }
        val albums = library?.albums.orEmpty().associateBy {
            Disc.keyOf(it.artist, it.title.orEmpty())
        }
        val away = mine.filterKeys { it !in albums }.values.flatten().map { item(it, null) }
        return away + library?.albums.orEmpty().flatMap { album ->
            val key = Disc.keyOf(album.artist, album.title.orEmpty())
            val here = mine[key].orEmpty().map { it.copy(year = it.year ?: yearOf(album)) }
            if (here.isEmpty() && choice.show == ShelfShow.ALL) {
                listOf(item(made(album, choice.format), album))
            } else {
                here.map { item(it, album) }
            }
        }
    }

    /** How an album stands there of which no disc is owned. */
    private fun made(album: Album, format: DiscFormat?) = Disc(
        format ?: DiscFormat.RECORD,
        album.artist.orEmpty(),
        album.title.orEmpty(),
        yearOf(album)
    )

    private fun yearOf(album: Album) = SongText.year(album.year)

    private fun about(
        state: DiscShelf.State,
        library: LibraryAlbums.All?,
        choice: ShelfChoice
    ): String = when {
        choice.isMarking ->
            text(
                if (choice.format ==
                    null
                ) {
                    R.string.shelf_marking_pick
                } else {
                    R.string.shelf_marking_hint
                }
            )

        choice.show == ShelfShow.WISHES -> counts(state.wanted) ?: text(R.string.disc_none_wanted)

        choice.show == ShelfShow.MINE -> counts(state.owned) ?: text(R.string.disc_none_owned)

        library == null -> text(R.string.shelf_loading)

        else -> lines(
            SongText.line(
                count(R.plurals.n_shelf_albums, library.albums.size),
                counts(state.owned)?.let { resources.getString(R.string.shelf_owned, it) }
            ),
            text(R.string.shelf_part).takeIf { !library.isWhole }
        )
    }

    /** Such as "12 records" and "30 CDs" beside each other; null for none. */
    private fun counts(discs: List<Disc>): String? = DiscFormat.entries.mapNotNull { format ->
        discs.count { it.format == format }.takeIf { it > 0 }?.let { count(format.count, it) }
    }.takeIf { it.isNotEmpty() }?.joinToString()

    fun titles(
        kind: TitleKind,
        state: TitleShelf.State,
        posters: Posters.State,
        choice: ShelfChoice,
        belongings: Belongings.State = Belongings.State(),
        /** Null when no folder of them was chosen. */
        audio: List<AudioBook>? = null
    ): List<Identifiable> {
        val isMovie = kind == TitleKind.MOVIE
        val hasPosters = isMovie && posters.pictures != null
        val mine = state.titles.filter { it.kind.shelf == kind.shelf }
        val photos = extras()
        val hasPictures =
            hasPosters || mine.any { it.cover != null || photos.photo(it.photo) != null }
        val owned = mine.map {
            TitleRow.Owned(
                it,
                state.book.factsOf(it.named),
                hasPictures,
                photos.photo(it.photo) ?: posters.of(it) ?: it.coverAddress?.let(::WebPicture),
                belongings.loan(Thing.of(it))?.who
            )
        }
        val steam = state.steam.takeIf { kind == TitleKind.GAME }.orEmpty()
            .map { TitleRow.Steam(it, state.book.factsOf(it.named)) }
        val books = audio.takeIf { kind == TitleKind.BOOK }.orEmpty()
            .map { TitleRow.Audio(it, state.book.factsOf(it.named)) }
        val all = owned + steam + books
        val hasLoans = owned.any { it.lentTo != null }
        val (second, first) = all.partition { it is TitleRow.Steam || it.isShow() }
        val hasParts =
            if (kind == TitleKind.GAME) steam.isNotEmpty() else first.any() && second.any()
        val parted = when (choice.part.takeIf { hasParts }) {
            ShelfPart.FIRST -> first
            ShelfPart.SECOND -> second
            else -> all
        }
        val progressed = if (kind.hasStatus && choice.progress != null) {
            parted.filter { ProgressState.of(it.facts) == choice.progress }
        } else {
            parted
        }
        val items = (
            if (choice.lentOnly) {
                progressed.filter { (it as? TitleRow.Owned)?.lentTo != null }
            } else {
                progressed
            }
            ).sortedWith(byName)
        val about = if (kind == TitleKind.GAME) {
            games(owned.size, steam.size, all)
        } else {
            count(kind, owned, first.size, second.size)
        }
        return listOfNotNull(
            ShelfControls(choice, hasParts, hasLoans),
            Section(
                R.string.disc_owned_title,
                lines(about, audioHint(kind, audio), notShared()),
                R.string.title_add
            ),
            PosterRow(hasPosters).takeIf { isMovie && posters.isRead && all.isNotEmpty() }
        ) + shown(ordered(items, choice.order), choice.seen)
    }
    private fun TitleRow.isShow() = this is TitleRow.Owned && (title.isTv || title.isComic)

    private fun ordered(
        items: List<TitleRow>,
        order: ShelfSort
    ): List<Pair<String?, List<TitleRow>>> {
        // A collection goes by the name it was given last.
        val names = items.filterIsInstance<TitleRow.Owned>().sortedBy { it.title.changedAt }
            .associate { normed(it.title.format) to it.title.formatName }
        return parts(items, order, names)
    }

    private fun parts(items: List<TitleRow>, order: ShelfSort, names: Map<String, String>) =
        when (order) {
            ShelfSort.NAME -> listOf(null to items)

            ShelfSort.YEAR -> byYear(items) { it.named.year }

            ShelfSort.GROUP -> ShelfOrder.byGroup(items, text(R.string.title_steam)) {
                (it as? TitleRow.Owned)?.title?.let { title -> names[normed(title.format)] }
            }

            ShelfSort.MAKER -> ShelfOrder.byGroup(items, text(R.string.kind_no_author)) {
                it.by
            }

            ShelfSort.RATING -> ShelfOrder.ranked(items, text(R.string.shelf_not_rated)) {
                it.facts.rating?.toLong() ?: 0
            }

            ShelfSort.PLAYED -> ShelfOrder.ranked(items, text(R.string.shelf_not_played)) {
                it.facts.minutes
            }
        }

    private fun movies(movies: Int, shows: Int) = SongText.line(
        count(R.plurals.n_only_movies, movies).takeIf { movies > 0 },
        count(R.plurals.n_shows, shows).takeIf { shows > 0 }
    ).ifEmpty { text(R.string.title_no_movies) }

    private fun books(books: Int, comics: Int) = SongText.line(
        count(R.plurals.n_books, books).takeIf { books > 0 },
        count(R.plurals.n_comics, comics).takeIf { comics > 0 }
    ).ifEmpty { text(R.string.kind_no_books) }

    /** Three of the same are three. */
    private fun count(
        kind: TitleKind,
        owned: List<TitleRow.Owned>,
        first: Int,
        second: Int
    ): String {
        if (kind == TitleKind.MOVIE) return movies(first, second)
        if (kind == TitleKind.BOOK) return books(first, second)
        val words = KindText.of(kind)
        return if (owned.isEmpty()) {
            text(words.none)
        } else {
            count(
                words.count,
                owned.sumOf {
                    it.title.count
                }
            )
        }
    }

    private fun games(owned: Int, steam: Int, all: List<TitleRow>): String {
        if (all.isEmpty()) return text(R.string.title_no_games)
        val games = count(R.plurals.n_games, owned)
        // A game that is owned twice was still played once.
        val minutes = all.distinctBy { it.named.nameKey to it.facts }.sumOf { it.facts.minutes }
        return lines(
            if (steam ==
                0
            ) {
                games
            } else {
                resources.getString(R.string.shelf_disc_and_steam, games, steam)
            },
            TitleText.length(resources, minutes)?.let {
                resources.getString(R.string.shelf_played, it)
            }
        )
    }

    private fun <T : ShelfThing> byYear(items: List<T>, year: (T) -> Int?) = ShelfOrder.byYear(
        items,
        text(R.string.shelf_no_year),
        { resources.getString(R.string.shelf_decade, it) },
        year
    )

    private fun shown(
        parts: List<Pair<String?, List<ShelfThing>>>,
        look: ShelfLook
    ): List<Identifiable> = parts.flatMap { (heading, things) ->
        listOfNotNull(heading?.let(::ShelfHeading)) + things.map {
            when (look) {
                ShelfLook.FRONTS -> ShelfFront(it)
                ShelfLook.SPINES -> ShelfSpine(it)
                ShelfLook.LIST -> it
            }
        }
    }

    private fun notShared() = text(R.string.disc_not_shared).takeIf { !isShared() }

    private fun audioHint(kind: TitleKind, audio: List<AudioBook>?) =
        text(R.string.kind_audio_hint).takeIf { kind == TitleKind.BOOK && audio == null }

    private fun lines(vararg lines: String?) = lines.filterNotNull().joinToString("\n")

    private fun text(@StringRes id: Int) = resources.getString(id)

    private fun count(id: Int, count: Int) = resources.getQuantityString(id, count, count)
}
