/*
 * LyricsStyle.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.lyrics

import android.graphics.Typeface
import android.view.Gravity
import org.moire.ultrasonic.util.StringSetting

/** How the lyrics look, with the choices that every Discus has. */
object LyricsStyle {
    private var sizeText by StringSetting("lyrics_size", "100")
    private var fontKey by StringSetting("lyrics_font", "plain")
    private var sideKey by StringSetting("lyrics_side", "auto")
    private var linesText by StringSetting("lyrics_lines", "0")

    /** Times the usual size. */
    val size: Float get() = (sizeText.toFloatOrNull() ?: PER_CENT) / PER_CENT

    val font: Typeface
        get() = when (fontKey) {
            "serif" -> Typeface.SERIF
            "typewriter" -> Typeface.MONOSPACE
            else -> Typeface.DEFAULT
        }

    /** [usual] is where the page has them by itself. */
    fun side(usual: Int): Int = when (sideKey) {
        "left" -> Gravity.START or Gravity.CENTER_VERTICAL
        "center" -> Gravity.CENTER
        else -> usual
    }

    /** Whether a line that is [away] lines from the sung one stays hidden. */
    fun hides(away: Int): Boolean {
        val shown = linesText.toIntOrNull() ?: 0
        return shown > 0 && away > shown / 2
    }

    private const val PER_CENT = 100f
}
