/*
 * RichMotionTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test

class RichMotionTest {
    private fun resolve(
        mode: UiMode = UiMode.COMPLEX,
        chosen: PowerProfile = PowerProfile.BALANCED,
        auto: Boolean = true,
        phone: PowerState = PowerState(),
        choice: RichMotionChoice = RichMotionChoice.AUTO,
        weak: Boolean = false,
        android: Boolean = true
    ) = RichMotion.resolve(
        mode.profile,
        PowerRules.resolve(chosen, auto, phone),
        choice,
        weak,
        android
    )

    @Test
    fun `runs in complex on a capable phone, never in simple`() {
        resolve() shouldBeEqualTo RichMotionState.ON
        resolve(mode = UiMode.SIMPLE, choice = RichMotionChoice.ALWAYS) shouldBeEqualTo
            RichMotionState.SIMPLE_MODE
    }

    @Test
    fun `stops by itself on low battery, battery saver and a warm phone`() {
        listOf(
            PowerState(lowBattery = true),
            PowerState(systemSaver = true),
            PowerState(thermal = Thermal.MODERATE),
            PowerState(thermal = Thermal.SEVERE)
        ).forEach { phone ->
            resolve(phone = phone) shouldBeEqualTo RichMotionState.SAVING_POWER
            // The slower phones choice does not override the battery.
            resolve(phone = phone, choice = RichMotionChoice.ALWAYS) shouldBeEqualTo
                RichMotionState.SAVING_POWER
        }
        resolve(chosen = PowerProfile.BATTERY_SAVER) shouldBeEqualTo RichMotionState.SAVING_POWER
    }

    @Test
    fun `a nearly empty battery stops it even with the automatic saver off`() {
        resolve(auto = false, phone = PowerState(criticalBattery = true)) shouldBeEqualTo
            RichMotionState.SAVING_POWER
    }

    @Test
    fun `a weak phone needs the user's word`() {
        resolve(weak = true) shouldBeEqualTo RichMotionState.WEAK_PHONE
        resolve(weak = true, choice = RichMotionChoice.ALWAYS) shouldBeEqualTo RichMotionState.ON
    }

    @Test
    fun `the setting and android's own switch turn it off`() {
        resolve(choice = RichMotionChoice.OFF) shouldBeEqualTo RichMotionState.TURNED_OFF
        resolve(android = false) shouldBeEqualTo RichMotionState.ANDROID_OFF
        RichMotionChoice.parse(null) shouldBeEqualTo RichMotionChoice.AUTO
    }
}
