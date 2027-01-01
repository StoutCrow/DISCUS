/*
 * PowerSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/**
 * Power settings, kept out of [Settings] so this area has its own file. The keys are plain
 * strings: the Settings screen (wave 3) uses the same text in its XML.
 */
object PowerSettings {
    const val KEY_PROFILE = "power_profile"
    const val KEY_AUTO = "power_auto"

    /** A [PowerProfile.key]; unset reads as Balanced. Switching the UI mode never writes it. */
    var profile by StringSetting(KEY_PROFILE, PowerProfile.BALANCED.key)

    /** Automatic battery saver (plan section 1.3), on by default. */
    var auto by BooleanSetting(KEY_AUTO, true)
}
