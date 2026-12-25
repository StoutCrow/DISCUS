/*
 * StageSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.moire.ultrasonic.view.analog.AnalogLook

/** Analog mode, and the player in full screen. */
object StageSettings {
    private const val LOOK = "car_look"
    private const val ANALOG = "stage_analog"
    private const val AFTER_S = "30"
    private var lookKey by StringSetting(LOOK, AnalogLook.VINYL.key)
    private var after by StringSetting("stage_after", AFTER_S)

    var analog by BooleanSetting(ANALOG, false)

    /** The last of the three machines. */
    var look: AnalogLook
        get() = AnalogLook.parse(lookKey)
        set(value) {
            lookKey = value.key
        }

    /** The machine that plays, or null for the cover. */
    val lookNow: AnalogLook? get() = look.takeIf { analog }

    /** Zero: never by itself. */
    val afterSeconds: Int get() = after.toIntOrNull() ?: 0
    var clock by BooleanSetting("car_clock", true)
    var details by BooleanSetting("stage_details", true)
    var lyrics by BooleanSetting("stage_lyrics", true)
    var quality by BooleanSetting("stage_quality", true)
    var upNext by BooleanSetting("stage_up_next", true)
    var awake by BooleanSetting("stage_awake", true)

    /** Who had picked a look for standby gets it in the player. */
    fun takeOver() {
        val kept = Settings.preferences
        if (!kept.contains(ANALOG)) analog = kept.contains(LOOK)
    }
}
