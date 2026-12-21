/*
 * ViewSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/** How lists look, where the user can choose. The Settings screen uses the same keys in XML. */
object ViewSettings {
    /** A small cover on song rows. */
    var songCovers by BooleanSetting("song_covers", true)

    private var columns by StringSetting("album_grid_columns", "3")

    val albumColumns: Int get() = columns.toIntOrNull()?.coerceIn(2, 4) ?: 3
}
