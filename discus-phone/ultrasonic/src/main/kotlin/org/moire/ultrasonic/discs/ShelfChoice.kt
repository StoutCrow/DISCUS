/*
 * ShelfChoice.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import androidx.annotation.StringRes
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.StringSetting

/** How a shelf looks: cases that face out, cases from the side, or lines of text. */
enum class ShelfLook(@param:StringRes val title: Int) {
    FRONTS(R.string.shelf_fronts),
    SPINES(R.string.shelf_spines),
    LIST(R.string.shelf_list)
}

/** What the shelf of music has on it. */
enum class ShelfShow(@param:StringRes val title: Int) {
    ALL(R.string.shelf_all_albums),
    MINE(R.string.shelf_mine),
    WISHES(R.string.disc_wanted_title)
}

/** What a shelf of movies or games has on it: all, or one of its two sorts. */
enum class ShelfPart(
    @param:StringRes private val movie: Int,
    @param:StringRes private val game: Int,
    @param:StringRes private val book: Int
) {
    ALL(R.string.title_all, R.string.title_all, R.string.title_all),
    FIRST(R.string.title_only_movies, R.string.shelf_on_disc, R.string.kind_books),
    SECOND(R.string.title_only_tv, R.string.title_steam, R.string.kind_comics);

    @StringRes
    fun titleFor(kind: TitleKind) = when (kind) {
        TitleKind.MOVIE -> movie
        TitleKind.BOOK -> book
        else -> game
    }
}

enum class ShelfSort {
    NAME,
    YEAR,

    /** By genre, format or console. */
    GROUP,
    RATING,
    PLAYED,

    /** By author. */
    MAKER;

    @StringRes
    fun titleFor(kind: TitleKind?) = when (this) {
        NAME -> R.string.shelf_by_name
        YEAR -> R.string.disc_year
        GROUP -> kind?.let { KindText.of(it).format } ?: R.string.shelf_genre
        RATING -> R.string.shelf_rating
        PLAYED -> R.string.title_play_time
        MAKER -> R.string.kind_author
    }

    companion object {
        fun of(kind: TitleKind?) = when (kind) {
            null -> listOf(NAME, YEAR, GROUP)
            TitleKind.MOVIE -> listOf(NAME, YEAR, GROUP, RATING)
            TitleKind.GAME -> listOf(NAME, YEAR, GROUP, RATING, PLAYED)
            TitleKind.BOOK -> listOf(NAME, MAKER, YEAR, GROUP, RATING)
            TitleKind.CONSOLE, TitleKind.TECH -> listOf(NAME, YEAR, GROUP)
            TitleKind.ITEM -> listOf(GROUP, NAME, YEAR, RATING)
            else -> listOf(NAME, YEAR, GROUP, RATING)
        }
    }
}

/** Everything the user picks for one shelf of the Collection. */
data class ShelfChoice(
    val kind: TitleKind? = null,
    /** Null for each disc in the format it is owned in. */
    val format: DiscFormat? = null,
    val look: ShelfLook = ShelfLook.FRONTS,
    val sort: ShelfSort = ShelfSort.NAME,
    val show: ShelfShow = ShelfShow.ALL,
    val part: ShelfPart = ShelfPart.ALL,
    /** Filter by 3-state progress on status-bearing shelves. */
    val progress: ProgressState? = null,
    /** Filter to items currently lent out. */
    val lentOnly: Boolean = false,
    /** A tap says that an album is owned, or no longer. */
    val isMarking: Boolean = false
) {
    /** The orders of another shelf don't count for this one. */
    val order get() = ShelfSort.of(kind).let { all -> sort.takeIf { it in all } ?: all[0] }

    val looks
        get() = if (kind == null) ShelfLook.entries else ShelfLook.entries - ShelfLook.SPINES

    val seen get() = look.takeIf { it in looks } ?: ShelfLook.FRONTS

    /** What is kept for the next time; marking is over when the page is left. */
    fun encode() = listOfNotNull(
        name(kind),
        format?.name,
        look.name,
        sort.name,
        show.name,
        progress?.name?.let { "P:$it" },
        "LENT".takeIf { lentOnly }
    ).joinToString(",")

    companion object {
        private var saved by StringSetting("shelf_choice", "")

        /** Each shelf has its own, on a line that starts with its [name]. */
        private fun name(kind: TitleKind?) = kind?.name ?: "MUSIC"

        fun load(kind: TitleKind?) = decode(kind, saved)

        fun save(choice: ShelfChoice) {
            saved = with(saved, choice)
        }

        fun with(text: String, choice: ShelfChoice) =
            (text.lines().filter { !isOf(choice.kind, it) } + choice.encode())
                .filter { it.isNotEmpty() }.joinToString("\n")

        private fun isOf(kind: TitleKind?, line: String) = line.startsWith(name(kind) + ",")

        fun decode(kind: TitleKind?, text: String): ShelfChoice {
            val words = text.lines().find { isOf(kind, it) }.orEmpty().split(',')
            return ShelfChoice(
                kind,
                DiscFormat.entries.find { it.name in words },
                ShelfLook.entries.find { it.name in words } ?: ShelfLook.FRONTS,
                ShelfSort.entries.find { it.name in words } ?: ShelfSort.of(kind)[0],
                ShelfShow.entries.find { it.name in words } ?: ShelfShow.ALL,
                progress = ProgressState.entries.find { "P:${it.name}" in words }
                    ?.takeIf { kind?.hasStatus == true },
                lentOnly = "LENT" in words
            )
        }
    }
}

/** Cuts a shelf that is in order by name into parts, each with a heading or none. */
object ShelfOrder {
    private const val DECADE = 10

    /** The oldest first; those without a year come last, as [unknown]. */
    fun <T> byYear(
        all: List<T>,
        unknown: String,
        decade: (Int) -> String,
        year: (T) -> Int?
    ): List<Pair<String?, List<T>>> = all
        .groupBy { thing -> year(thing)?.takeIf { it > 0 }?.let { it / DECADE * DECADE } }
        .entries.sortedBy { it.key ?: Int.MAX_VALUE }
        .map { (start, things) -> (start?.let(decade) ?: unknown) to things.sortedBy(year) }

    /** Those of no group come last, as [none]. */
    fun <T> byGroup(
        all: List<T>,
        none: String,
        group: (T) -> String?
    ): List<Pair<String?, List<T>>> {
        val groups = all.groupBy { group(it)?.trim()?.lowercase().orEmpty() }
        return groups.entries.sortedWith(compareBy({ it.key.isEmpty() }, { it.key }))
            .map { (key, things) ->
                (if (key.isEmpty()) none else group(things[0])?.trim()) to things
            }
    }

    /** The most first; those with nothing have a heading of their own, [none]. */
    fun <T> ranked(all: List<T>, none: String, by: (T) -> Long): List<Pair<String?, List<T>>> {
        val (with, without) = all.partition { by(it) > 0 }
        return listOf(null to with.sortedByDescending(by), none to without)
            .filter { it.second.isNotEmpty() }
    }
}
