/*
 * PowerRulesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.util.PowerProfile.BALANCED
import org.moire.ultrasonic.util.PowerProfile.BATTERY_SAVER
import org.moire.ultrasonic.util.PowerProfile.PERFORMANCE

class PowerRulesTest {
    @Test
    fun `low battery enters below 20 and leaves at 25`() {
        // Not low yet: 19 enters, 20 to 24 do not.
        PowerRules.lowBattery(false, 19, charging = false).shouldBeTrue()
        PowerRules.lowBattery(false, 20, charging = false).shouldBeFalse()
        PowerRules.lowBattery(false, 24, charging = false).shouldBeFalse()
        PowerRules.lowBattery(false, 25, charging = false).shouldBeFalse()
        // Already low: stays low through 20 to 24, leaves at 25.
        PowerRules.lowBattery(true, 19, charging = false).shouldBeTrue()
        PowerRules.lowBattery(true, 20, charging = false).shouldBeTrue()
        PowerRules.lowBattery(true, 24, charging = false).shouldBeTrue()
        PowerRules.lowBattery(true, 25, charging = false).shouldBeFalse()
        // A charger ends it at any level.
        PowerRules.lowBattery(true, 5, charging = true).shouldBeFalse()
    }

    @Test
    fun `critical battery is below 10 percent on battery only`() {
        PowerRules.criticalBattery(9, charging = false).shouldBeTrue()
        PowerRules.criticalBattery(10, charging = false).shouldBeFalse()
        PowerRules.criticalBattery(9, charging = true).shouldBeFalse()
    }

    @Test
    fun `nothing reported keeps the chosen profile`() {
        PowerProfile.entries.forEach { chosen ->
            val r = PowerRules.resolve(chosen, auto = true, PowerState())
            r.profile shouldBeEqualTo chosen
            r.reason shouldBeEqualTo PowerReason.CHOSEN
            r.backgroundPaused.shouldBeFalse()
        }
    }

    @Test
    fun `low battery and system saver cap at battery saver with a reason`() {
        val low = PowerRules.resolve(PERFORMANCE, true, PowerState(lowBattery = true))
        low.profile shouldBeEqualTo BATTERY_SAVER
        low.reason shouldBeEqualTo PowerReason.LOW_BATTERY
        val system = PowerRules.resolve(BALANCED, true, PowerState(systemSaver = true))
        system.profile shouldBeEqualTo BATTERY_SAVER
        system.reason shouldBeEqualTo PowerReason.SYSTEM_SAVER
        // Already chosen: the user's choice is the reason.
        PowerRules.resolve(
            BATTERY_SAVER,
            true,
            PowerState(lowBattery = true)
        ).reason shouldBeEqualTo
            PowerReason.CHOSEN
    }

    @Test
    fun `thermal moderate caps at balanced and pauses background, severe caps at saver`() {
        val moderate = PowerRules.resolve(PERFORMANCE, true, PowerState(thermal = Thermal.MODERATE))
        moderate.profile shouldBeEqualTo BALANCED
        moderate.reason shouldBeEqualTo PowerReason.THERMAL
        moderate.backgroundPaused.shouldBeTrue()
        PowerRules.resolve(BATTERY_SAVER, true, PowerState(thermal = Thermal.MODERATE))
            .profile shouldBeEqualTo BATTERY_SAVER
        PowerRules.resolve(PERFORMANCE, true, PowerState(thermal = Thermal.SEVERE))
            .profile shouldBeEqualTo BATTERY_SAVER
    }

    @Test
    fun `auto off keeps the choice but metered and critical battery still apply`() {
        val state = PowerState(
            lowBattery = true,
            criticalBattery = true,
            systemSaver = true,
            thermal = Thermal.SEVERE,
            metered = true
        )
        val r = PowerRules.resolve(PERFORMANCE, auto = false, state)
        r.profile shouldBeEqualTo PERFORMANCE
        r.backgroundPaused.shouldBeTrue()
        r.metered.shouldBeTrue()
        PowerRules.resolve(PERFORMANCE, false, PowerState(thermal = Thermal.SEVERE))
            .backgroundPaused.shouldBeFalse()
    }

    @Test
    fun `effective profile is never richer than the chosen one`() {
        val states = listOf(
            PowerState(),
            PowerState(lowBattery = true),
            PowerState(systemSaver = true),
            PowerState(thermal = Thermal.MODERATE),
            PowerState(thermal = Thermal.SEVERE),
            PowerState(charging = true, metered = false)
        )
        PowerProfile.entries.forEach { chosen ->
            states.forEach { state ->
                listOf(true, false).forEach { auto ->
                    (PowerRules.resolve(chosen, auto, state).profile >= chosen).shouldBeTrue()
                }
            }
        }
    }

    @Test
    fun `charge boost only when charging on unmetered and not paused`() {
        PowerRules.resolve(BALANCED, true, PowerState(charging = true)).chargeBoost.shouldBeTrue()
        PowerRules.resolve(BALANCED, true, PowerState(charging = true, metered = true))
            .chargeBoost.shouldBeFalse()
        PowerRules.resolve(BALANCED, true, PowerState(charging = true, thermal = Thermal.MODERATE))
            .chargeBoost.shouldBeFalse()
        PowerRules.resolve(BALANCED, true, PowerState()).chargeBoost.shouldBeFalse()
    }
}
