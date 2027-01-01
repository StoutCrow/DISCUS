/*
 * SongText.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import android.content.res.Resources
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Track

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

    private val noAlbum = setOf("[unknown album]", "unknown album", "<unknown>")

    /** The name of an album; null for what servers call the songs that have none. */
    fun album(name: String?): String? =
        name?.trim()?.takeIf { it.isNotEmpty() && it.lowercase() !in noAlbum }

    /** Songs that only share a folder repeat a number, or have none; then none is shown. */
    fun hasOrder(songs: List<Track>): Boolean {
        val places = songs.filter { (it.track ?: 0) > 0 }.map { it.discNumber to it.track }
        return places.isNotEmpty() && places.distinct().size == places.size
    }

    /** The title of an album's page; null stays unknown. */
    fun albumPage(resources: Resources, name: String?): String? =
        if (name == null) null else album(name) ?: resources.getString(R.string.album_none_page)

    /** What to call [album] in a list, and the line under it. Songs without one go by artist. */
    fun albumLines(resources: Resources, album: Album): Pair<String, String> {
        val name = album(album.title ?: album.album)
        val artist = artists(album.artist)
        if (name != null) return name to artist
        val none = resources.getString(R.string.album_none)
        return if (artist.isEmpty()) none to "" else artist to none
    }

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
