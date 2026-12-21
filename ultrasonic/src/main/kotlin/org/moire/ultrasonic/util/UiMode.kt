/*
 * UiMode.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import android.content.SharedPreferences
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.moire.ultrasonic.R

/**
 * What a mode changes. Screens read these fields instead of asking which mode is active, so
 * the difference between Simple and Complex lives in this one place (docs/PARITY-SPEC.md).
 *
 * @property animations crossfades and other transitions; also gates per-frame decorative work
 * @property coverColors colour taken from the cover art tints the now-playing screen
 * @property maxCoverPx upper bound for decoded cover bitmaps (the disk cache is unaffected)
 * @property progressIntervalMs refresh period of the now-playing progress while it is visible
 * @property rowThumbnails track rows show a small cover; Simple keeps rows flat (text only)
 * @property lyricsTickMs how often the synced lyrics check the playback position
 * @property lyricsLargeType large lyric type with smooth scrolling; Simple is plain and bold-only
 */
data class UiProfile(
    val animations: Boolean,
    val coverColors: Boolean,
    val maxCoverPx: Int,
    val progressIntervalMs: Long,
    val rowThumbnails: Boolean,
    val lyricsTickMs: Long = SIMPLE_LYRICS_TICK_MS,
    val lyricsLargeType: Boolean = false
)

enum class UiMode(val key: String, val profile: UiProfile) {
    SIMPLE(
        "simple",
        UiProfile(
            animations = false,
            coverColors = false,
            maxCoverPx = SIMPLE_COVER_PX,
            progressIntervalMs = SIMPLE_PROGRESS_MS,
            rowThumbnails = false
        )
    ),
    COMPLEX(
        "complex",
        UiProfile(
            animations = true,
            coverColors = true,
            maxCoverPx = COMPLEX_COVER_PX,
            progressIntervalMs = COMPLEX_PROGRESS_MS,
            rowThumbnails = true,
            lyricsTickMs = COMPLEX_LYRICS_TICK_MS,
            lyricsLargeType = true
        )
    );

    companion object {
        /** Unknown or missing values mean [SIMPLE], the default. */
        fun parse(key: String?): UiMode = entries.firstOrNull { it.key == key } ?: SIMPLE
    }
}

private const val SIMPLE_COVER_PX = 512
private const val COMPLEX_COVER_PX = 1024
private const val SIMPLE_PROGRESS_MS = 1000L
private const val COMPLEX_PROGRESS_MS = 500L

// Spec: Simple updates the lyrics at most 4 times a second.
private const val SIMPLE_LYRICS_TICK_MS = 250L
private const val COMPLEX_LYRICS_TICK_MS = 100L

/**
 * The active [UiMode], persisted in [Settings.uiMode]. [mode] is a flow: screens collect it
 * and the change applies at once, without restarting the app.
 */
object UiModes {
    // The preferences keep listeners weakly, so the listener has to be held here.
    // Any change re-reads the mode: StateFlow ignores an equal value, so this is cheap and does
    // not depend on matching the preference key.
    private val listener = SharedPreferences.OnSharedPreferenceChangeListener { _, _ -> refresh() }

    val mode: StateFlow<UiMode> by lazy {
        Settings.preferences.registerOnSharedPreferenceChangeListener(listener)
        state
    }

    private val state by lazy { MutableStateFlow(UiMode.parse(Settings.uiMode)) }

    val current: UiMode get() = mode.value

    val profile: UiProfile get() = current.profile

    fun set(newMode: UiMode) {
        Settings.uiMode = newMode.key
        refresh()
    }

    private fun refresh() {
        state.value = UiMode.parse(Settings.uiMode)
    }
}
