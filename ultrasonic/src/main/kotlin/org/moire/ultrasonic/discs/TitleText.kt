/*
 * TitleText.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.content.res.Resources
import androidx.annotation.StringRes
import java.text.NumberFormat
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.time.format.DateTimeParseException
import java.time.format.FormatStyle
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.SongText

/** How far the user is with a movie, show or game. */
enum class TitleStatus(
    val word: String,
    @param:StringRes private val movie: Int,
    @param:StringRes private val game: Int
) {
    PLANNED("planned", R.string.title_want_to_watch, R.string.title_want_to_play),
    STARTED("started", R.string.title_watching, R.string.title_playing),
    FINISHED("finished", R.string.title_watched, R.string.title_finished),
    STOPPED("stopped", R.string.title_stopped, R.string.title_stopped);

    @StringRes
    fun titleFor(kind: TitleKind) = if (kind == TitleKind.MOVIE) movie else game
}

/** How what is known about a title is written. */
object TitleText {
    private const val MINUTE_S = 60
    private const val STAR = 2.0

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
        val stars = about.rating?.let {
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
            length(resources, about.minutes)
        )
    }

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
        return (listOfNotNull(day(about.date)?.let(::day)) + times).joinToString("\n")
    }
}
