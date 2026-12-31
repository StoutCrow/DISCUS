/*
 * ThemeSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import androidx.annotation.StyleRes
import org.moire.ultrasonic.R

/**
 * Colour settings, kept out of [Settings] so this area has its own file. The Settings screen
 * row "Colours" (Discus colours / Match my phone) comes with the settings wave and uses the
 * same key text in its XML.
 */
object ThemeSettings {
    const val KEY_MATCH_PHONE = "colours_match_phone"
    const val KEY_ACCENT = "accent_colour"
    const val KEY_COVER_COLOURS = "cover_colours"
    const val KEY_LYRICS_WORD_SWEEP = "lyrics_word_sweep"

    /** Synced lyrics light up word by word as sung; off lights whole lines only. */
    var lyricsWordSweep by BooleanSetting(KEY_LYRICS_WORD_SWEEP, true)

    /** Android 12+: lay the wallpaper (dynamic) colours over the fixed palette. Off by default. */
    var matchPhone by BooleanSetting(KEY_MATCH_PHONE, false)

    /** The chosen accent ("default" keeps the theme's own). */
    var accent by StringSetting(KEY_ACCENT, "default")

    /** The playing song's cover tints the player, its lyrics, the mini player and the widget. */
    var coverColours by BooleanSetting(KEY_COVER_COLOURS, true)

    /** Complex mode: something around the record follows the music. */
    var visualizer by BooleanSetting("visualizer", true)

    /** What that looks like: the key of a Visual. */
    var visualizerStyle by StringSetting("visualizer_style", "grooves")

    var reactivity by StringSetting("visualizer_reactivity", "balanced")

    /** Another style every [VISUALIZER_AUTO_MS] while music plays, as in Disctop. */
    var visualizerAuto by BooleanSetting("visualizer_auto", false)

    const val VISUALIZER_AUTO_MS = 20_000L

    /** Complex mode: "disc", "framed" or "glow". */
    var coverStyle by StringSetting("cover_style", "disc")

    /** Colours that went when the list became the same on every device. */
    fun migrate() {
        when (accent) {
            "orange" -> accent = "amber"
            "pink" -> accent = "rose"
        }
        if (visualizerStyle == "waves") visualizerStyle = "ripples"
    }

    /** The theme overlay for an accent key, or null for the theme's own colours. */
    @StyleRes
    fun accentOverlay(key: String): Int? = when (key) {
        "green" -> R.style.Accent_Green
        "blue" -> R.style.Accent_Blue
        "red" -> R.style.Accent_Red
        "amber" -> R.style.Accent_Amber
        "teal" -> R.style.Accent_Teal
        "violet" -> R.style.Accent_Violet
        "rose" -> R.style.Accent_Rose
        "ultrasonic_2009" -> R.style.Accent_Ultrasonic2009
        else -> null
    }
}
