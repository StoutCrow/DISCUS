/*
 * CollectionStats.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.discs

import java.time.LocalDate
import java.time.YearMonth

/** A movie, show or game of the shelf, however many copies there are, with all that is known. */
data class StatTitle(
    val kind: TitleKind,
    val name: String,
    val year: Int?,
    val isTv: Boolean,
    val facts: TitleFacts
) {
    val minutes = facts.minutes
    val day: LocalDate? = TitleText.day(facts.date)

    /** For finding it in a file: its [year] may be unknown there. */
    val named get() = Named(kind, name, year)
}

/** What stands out on the shelves, counted as Disctop does (its docs/stats.md). */
class CollectionStats(val titles: List<StatTitle>) {
    val mostPlayed = titles.filter { it.kind == TitleKind.GAME && it.minutes > 0 }
        .sortedWith(compareByDescending<StatTitle> { it.minutes }.then(BY_NAME)).take(MOST)

    val bestRated = titles.filter { it.kind == TitleKind.MOVIE && it.facts.rating != null }
        .sortedWith(compareByDescending<StatTitle> { it.facts.rating }.then(BY_NAME)).take(MOST)

    /** Newest month first; null, last, holds those without a day. */
    val finished: List<Pair<YearMonth?, List<StatTitle>>> = titles
        .filter { it.facts.status == TitleStatus.FINISHED.word }
        .sortedWith(
            compareByDescending<StatTitle, LocalDate?>(nullsFirst()) {
                it.day
            }.then(BY_NAME)
        )
        .groupBy { title -> title.day?.let { YearMonth.from(it) } }.toList()

    companion object {
        private const val MOST = 10
        private val COUNTED =
            setOf(TitleKind.MOVIE, TitleKind.GAME, TitleKind.BOOK, TitleKind.BOARDGAME)

        /** The same order on every device: never that of a language. */
        val BY_NAME: Comparator<StatTitle> =
            compareBy<StatTitle> { normed(it.name) }.thenBy(nullsFirst()) { it.year }

        fun of(state: TitleShelf.State): CollectionStats {
            val book = state.book
            val years = HashMap<Named, Int?>()

            /** Copies without a year belong to the only year there is of the name. */
            fun key(one: Named) = one.nameKey to years.getOrPut(one) { book.yearOf(one) }
            val copies = state.titles.filter { it.kind in COUNTED }.groupBy { key(it.named) }
            val steam = state.steam.groupBy { key(it.named) }
            return CollectionStats(
                (copies.keys + steam.keys).map { key ->
                    val mine = copies[key].orEmpty()
                    val first = mine.minWithOrNull(compareBy({ it.addedAt }, { it.key }))
                    val name = first?.name
                        ?: steam.getValue(key).minBy { it.appId }.name
                    val kind = first?.kind ?: TitleKind.GAME
                    StatTitle(
                        kind,
                        name,
                        key.second,
                        mine.any { it.isTv },
                        book.factsOf(Named(kind, name, key.second))
                    )
                }
            )
        }
    }
}
