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
 * Both modes show the same things (cover colours, song covers, large lyrics); each of those has
 * its own setting. Simple is the light one, Complex adds motion.
 *
 * @property fades short crossfades; both modes have them, only saving power ends them
 * @property animations other short transitions, and covers beside the lists
 * @property richMotion moving cover colours, cover and lyrics animations; see [RichMotion]
 * @property maxCoverPx upper bound for decoded cover bitmaps (the disk cache is unaffected)
 * @property progressIntervalMs refresh period of the now-playing progress while it is visible
 * @property lyricsTickMs how often the synced lyrics check the playback position
 */
data class UiProfile(
    val fades: Boolean = true,
    val animations: Boolean,
    val richMotion: Boolean,
    val maxCoverPx: Int,
    val progressIntervalMs: Long,
    val lyricsTickMs: Long
)

enum class UiMode(val key: String, val profile: UiProfile) {
    SIMPLE(
        "simple",
        UiProfile(
            animations = false,
            richMotion = false,
            maxCoverPx = SIMPLE_COVER_PX,
            progressIntervalMs = SIMPLE_PROGRESS_MS,
            lyricsTickMs = SIMPLE_LYRICS_TICK_MS
        )
    ),
    COMPLEX(
        "complex",
        UiProfile(
            animations = true,
            richMotion = true,
            maxCoverPx = COMPLEX_COVER_PX,
            progressIntervalMs = COMPLEX_PROGRESS_MS,
            lyricsTickMs = COMPLEX_LYRICS_TICK_MS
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
