/*
 * HardwarePlayback.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import android.content.SharedPreferences
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.distinctUntilChanged

/**
 * Whether the phone's audio chip may decode the songs. The app then never gets to see the sound,
 * so the visualizer would stand still: while that is in use, songs are decoded by the app.
 */
object HardwarePlayback {
    /** The setting is on, but the visualizer needs the sound. */
    val heldBack get() = Settings.useHwOffload && !allowed()

    fun allowed() = resolve(Settings.useHwOffload, ThemeSettings.visualizer, RichMotion.state())

    /** Follows the settings while it is collected. */
    val states: Flow<Boolean>
        get() = callbackFlow {
            val listener = SharedPreferences.OnSharedPreferenceChangeListener { _, _ ->
                trySend(allowed())
            }
            Settings.preferences.registerOnSharedPreferenceChangeListener(listener)
            send(allowed())
            awaitClose {
                Settings.preferences.unregisterOnSharedPreferenceChangeListener(listener)
            }
        }.conflate().distinctUntilChanged()

    /**
     * Saving power does not count as "no visualizer": it comes and goes, and each change of
     * decoder interrupts the music for a moment.
     */
    fun resolve(wanted: Boolean, visualizer: Boolean, motion: RichMotionState): Boolean {
        val shown = when (motion) {
            RichMotionState.SIMPLE_MODE,
            RichMotionState.TURNED_OFF,
            RichMotionState.ANDROID_OFF -> false

            RichMotionState.ON,
            RichMotionState.SAVING_POWER,
            RichMotionState.WEAK_PHONE -> visualizer
        }
        return wanted && !shown
    }
}
