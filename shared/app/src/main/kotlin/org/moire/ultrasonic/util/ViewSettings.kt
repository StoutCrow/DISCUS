/*
 * ViewSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import android.content.res.Configuration
import kotlin.math.max

/** How lists look, where the user can choose. The Settings screen uses the same keys in XML. */
object ViewSettings {
    /** A small cover on song rows. */
    var songCovers by BooleanSetting("song_covers", true)

    private var columns by StringSetting("album_grid_columns", "3")
    private const val DEFAULT_COLUMNS = 3
    private val columnChoices = 2..4

    /** The choice is for an upright phone; lying down, the covers keep about that size. */
    fun albumColumns(screen: Configuration): Int {
        val upright = columns.toIntOrNull()?.coerceIn(columnChoices) ?: DEFAULT_COLUMNS
        return max(upright, upright * screen.screenWidthDp / max(1, screen.smallestScreenWidthDp))
    }
}
