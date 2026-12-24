/*
 * CarSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.moire.ultrasonic.view.StandbyLook

/** What happens when a cable goes into the headphone jack while Discus is open. */
enum class CarCable(val key: String) {
    OFFER("offer"),
    OPEN("open"),
    NOTHING("nothing");

    companion object {
        fun parse(key: String?): CarCable = entries.firstOrNull { it.key == key } ?: OFFER
    }
}

object CarSettings {
    private var cableKey by StringSetting("car_cable", CarCable.OFFER.key)
    private var lookKey by StringSetting("car_look", StandbyLook.VINYL.key)

    val cable get() = CarCable.parse(cableKey)

    var look: StandbyLook
        get() = StandbyLook.parse(lookKey)
        set(value) {
            lookKey = value.key
        }

    /** The standby screen has a clock. */
    var clock by BooleanSetting("car_clock", true)
}
