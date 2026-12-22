/*
 * SongText.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import android.content.res.Resources
import org.moire.ultrasonic.R

/** How the details of songs and albums are written, the same on every screen. */
object SongText {
    private const val SEPARATOR = " \u00B7 "
    private const val MINUTE_S = 60
    private const val HOUR_MIN = 60

    /** Facts beside each other; those that are missing leave no gap. */
    fun line(vararg facts: Any?): String =
        facts.mapNotNull { it?.toString()?.takeIf(String::isNotBlank) }.joinToString(SEPARATOR)

    /** Files list several artists with semicolons in between; people use commas. */
    fun artists(names: String?): String = names.orEmpty().split(';')
        .map(String::trim).filter(String::isNotEmpty).distinct().joinToString(", ")

    /** A year that is known; files without one say 0. */
    fun year(year: Int?): Int? = year?.takeIf { it > 0 }

    /** Whole minutes and hours: "4 min", "1 h 5 min". */
    fun length(resources: Resources, seconds: Long): String? {
        if (seconds <= 0) return null
        val (hours, minutes) = hoursAndMinutes(seconds)
        val short = resources.getString(R.string.length_minutes, minutes)
        return when {
            hours == 0L -> short
            minutes == 0L -> resources.getString(R.string.length_hours, hours)
            else -> resources.getString(R.string.length_hours, hours) + " " + short
        }
    }

    /** Rounded, but a short song is never 0 minutes long. */
    internal fun hoursAndMinutes(seconds: Long): Pair<Long, Long> {
        val minutes = ((seconds + MINUTE_S / 2) / MINUTE_S).coerceAtLeast(1)
        return minutes / HOUR_MIN to minutes % HOUR_MIN
    }
}
