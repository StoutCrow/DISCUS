/*
 * TitleText.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.content.res.Resources
import androidx.annotation.PluralsRes
import androidx.annotation.StringRes
import java.text.NumberFormat
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.time.format.DateTimeParseException
import java.time.format.FormatStyle
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.SongText

/** 3-state progress tracker across Movies & TV, Games, Books & Comics, and Board Games. */
enum class ProgressState(
    val status: TitleStatus,
    @param:StringRes val labelRes: Int
) {
    NOT_STARTED(TitleStatus.PLANNED, R.string.progress_not_started),
    IN_PROGRESS(TitleStatus.STARTED, R.string.progress_in_progress),
    FINISHED(TitleStatus.FINISHED, R.string.progress_finished);

    companion object {
        fun of(facts: TitleFacts): ProgressState = of(facts.status)

        fun of(statusWord: String?): ProgressState = when (statusWord) {
            TitleStatus.STARTED.word -> IN_PROGRESS
            TitleStatus.FINISHED.word -> FINISHED
            else -> NOT_STARTED
        }
    }
}

/** How far the user is with a movie, show or game. */
enum class TitleStatus(
    val word: String,
    @param:StringRes private val movie: Int,
    @param:StringRes private val game: Int,
    @param:StringRes private val book: Int,
    @param:StringRes private val boardGame: Int = game
) {
    PLANNED(
        "planned",
        R.string.title_want_to_watch,
        R.string.title_want_to_play,
        R.string.kind_want_to_read
    ),
    STARTED("started", R.string.title_watching, R.string.title_playing, R.string.kind_reading),
    FINISHED(
        "finished",
        R.string.title_watched,
        R.string.title_finished,
        R.string.kind_read,
        R.string.kind_played
    ),
    STOPPED("stopped", R.string.title_stopped, R.string.title_stopped, R.string.title_stopped);

    @StringRes
    fun titleFor(kind: TitleKind) = when (kind) {
        TitleKind.MOVIE -> movie
        TitleKind.BOOK -> book
        TitleKind.BOARDGAME -> boardGame
        else -> game
    }
}

/** How the app speaks of the things of a kind. */
data class KindText(
    @param:StringRes val shelf: Int,
    @param:StringRes val add: Int,
    @param:StringRes val edit: Int,
    @param:StringRes val format: Int,
    @param:StringRes val none: Int,
    @param:PluralsRes val count: Int
) {
    companion object {
        @Suppress("LongMethod") // one entry for each kind
        fun of(kind: TitleKind) = when (kind) {
            TitleKind.MOVIE -> KindText(
                R.string.title_movies,
                R.string.title_add_movie,
                R.string.title_edit_movie,
                R.string.title_format,
                R.string.title_no_movies,
                R.plurals.n_only_movies
            )

            TitleKind.GAME -> KindText(
                R.string.title_games,
                R.string.title_add_game,
                R.string.title_edit_game,
                R.string.title_machine,
                R.string.title_no_games,
                R.plurals.n_games
            )

            TitleKind.BOOK -> KindText(
                R.string.kind_books,
                R.string.kind_add_book,
                R.string.kind_edit_book,
                R.string.title_format,
                R.string.kind_no_books,
                R.plurals.n_books
            )

            TitleKind.BOARDGAME -> KindText(
                R.string.kind_board_games,
                R.string.kind_add_board_game,
                R.string.kind_edit_board_game,
                R.string.title_format,
                R.string.kind_no_board_games,
                R.plurals.n_board_games
            )

            TitleKind.CONSOLE, TitleKind.TECH -> KindText(
                R.string.kind_tech,
                R.string.kind_add_tech,
                R.string.kind_edit_tech,
                R.string.kind_type,
                R.string.kind_no_tech,
                R.plurals.n_tech
            )

            TitleKind.CARD -> KindText(
                R.string.kind_cards,
                R.string.kind_add_card,
                R.string.kind_edit_card,
                R.string.kind_card_game,
                R.string.kind_no_cards,
                R.plurals.n_cards
            )

            TitleKind.ITEM -> KindText(
                R.string.kind_collections,
                R.string.kind_add_item,
                R.string.kind_edit_item,
                R.string.kind_collection,
                R.string.kind_no_items,
                R.plurals.n_items
            )
        }
    }
}

/** How what is known about a title is written. */
object TitleText {
    private const val MINUTE_S = 60
    private const val STAR = 2.0
    private const val PERCENT = 100.0

    fun length(resources: Resources, minutes: Long) = SongText.length(resources, minutes * MINUTE_S)

    /** Null for what is no day. */
    fun day(date: String?): LocalDate? = try {
        date?.let(LocalDate::parse)
    } catch (@Suppress("SwallowedException") e: DateTimeParseException) {
        null
    }

    fun day(date: LocalDate): String =
        date.format(DateTimeFormatter.ofLocalizedDate(FormatStyle.MEDIUM))

    /** Such as a rating, "Finished" and "12 h" beside each other, after the other [facts]. */
    fun line(
        resources: Resources,
        kind: TitleKind,
        about: TitleFacts,
        vararg facts: String?
    ): String {
        val stars = about.rating?.takeIf { kind.hasRating }?.let {
            resources.getString(R.string.title_stars, NumberFormat.getInstance().format(it / STAR))
        }
        val status = about.status?.let { word ->
            TitleStatus.entries.find { it.word == word }
                ?.let { resources.getString(it.titleFor(kind)) } ?: word
        }
        return SongText.line(
            SongText.line(facts = facts),
            stars,
            status,
            about.place?.takeIf { about.status != TitleStatus.FINISHED.word }
                ?.let { place(resources, it) },
            length(resources, about.minutes)
        )
    }

    /** Such as "Page 120 of 535", "40%" or "2 h of 21 h". */
    fun place(resources: Resources, place: TitleNote): String? {
        val at = place.value?.toIntOrNull() ?: return null
        val end = place.of
        return when {
            place.what == TitleNote.What.LISTENED -> resources.getString(
                R.string.kind_time_of,
                SongText.length(resources, at.toLong()) ?: "0",
                SongText.length(resources, end?.toLong() ?: 0).orEmpty()
            )

            place.isPercent -> NumberFormat.getPercentInstance().format(at / PERCENT)

            end == null -> resources.getString(R.string.kind_page_at, at)

            else -> resources.getString(R.string.kind_page_of, at, end)
        }
    }

    /** Each on a line of its own. What a thing is about needs no name in front. */
    fun lines(resources: Resources, details: Map<TitleDetail, String>): List<String> =
        TitleDetail.entries.mapNotNull { detail ->
            details[detail]?.let {
                if (detail == TitleDetail.SYNOPSIS) it else named(resources, detail.label, it)
            }
        }

    /** The same for a disc; its tracks have a list of their own. */
    fun lines(resources: Resources, disc: DiscDetail): List<String> = listOfNotNull(
        disc.label?.let { named(resources, R.string.kind_label, it) },
        disc.catalog?.let { named(resources, R.string.kind_catalog, it) }
    ) + lines(resources, disc.details) + listOfNotNull(
        disc.count.takeIf { it > 1 }?.let { named(resources, R.string.kind_count, "$it") }
    )

    private fun named(resources: Resources, @StringRes name: Int, value: String) =
        resources.getString(R.string.kind_detail, resources.getString(name), value)

    /** The day of the status, and each place it was played with the time there. */
    fun details(resources: Resources, about: TitleFacts): String {
        val times = about.times.map { time ->
            val inIt = time.includes.filter { name ->
                about.times.any { normed(it.source) == normed(name) }
            }
            val where = if (inIt.isEmpty()) {
                time.source
            } else {
                resources.getString(
                    R.string.title_time_includes,
                    time.source,
                    inIt.joinToString()
                )
            }
            where + ": " + length(resources, time.minutes)
        }
        val place = about.place?.let { place(resources, it) }
        return (listOfNotNull(day(about.date)?.let(::day), place) + times).joinToString("\n")
    }
}
