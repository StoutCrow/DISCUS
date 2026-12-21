/*
 * ViewSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/** How lists look, where the user can choose. The Settings screen uses the same keys in XML. */
object ViewSettings {
    private var songCovers by StringSetting("song_row_covers", "auto")
    private var columns by StringSetting("album_grid_columns", "3")

    /** A small cover on song rows: the mode decides unless the user chose. */
    fun showSongCovers(modeDefault: Boolean): Boolean = when (songCovers) {
        "show" -> true
        "hide" -> false
        else -> modeDefault
    }

    val albumColumns: Int get() = columns.toIntOrNull()?.coerceIn(2, 4) ?: 3
}
