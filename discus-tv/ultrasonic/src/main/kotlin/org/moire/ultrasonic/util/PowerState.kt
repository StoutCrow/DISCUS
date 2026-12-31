/*
 * PowerState.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/** The phone's thermal state, reduced to what the rules use. */
enum class Thermal { NORMAL, MODERATE, SEVERE }

/**
 * What the phone reports, already reduced to the rule inputs so a flow of it only changes when
 * a rule could change. [lowBattery] is latched with hysteresis by [PowerRules.lowBattery].
 */
data class PowerState(
    val charging: Boolean = false,
    val lowBattery: Boolean = false,
    val criticalBattery: Boolean = false,
    val systemSaver: Boolean = false,
    val thermal: Thermal = Thermal.NORMAL,
    val metered: Boolean = false
)

/** Why the effective profile is what it is: the one line on the Settings > Power page. */
enum class PowerReason { CHOSEN, SYSTEM_SAVER, LOW_BATTERY, THERMAL }

/**
 * The result of the auto rules.
 *
 * @property profile the effective profile every consumer reads
 * @property backgroundPaused no background work at all (user-started work still runs)
 * @property metered network limits apply, whatever the profile
 * @property chargeBoost charging on an unmetered network: background work may use the
 *  Performance budget (never changes what the user sees)
 */
data class PowerResolution(
    val profile: PowerProfile,
    val reason: PowerReason,
    val backgroundPaused: Boolean,
    val metered: Boolean,
    val charging: Boolean,
    val chargeBoost: Boolean
)

/** The auto rules of plan section 1.3, as pure functions. */
object PowerRules {
    const val LOW_ENTER_PERCENT = 20
    const val LOW_LEAVE_PERCENT = 25
    const val CRITICAL_PERCENT = 10

    /** Below 20 percent on battery: low; it stays low until 25 percent or a charger. */
    fun lowBattery(wasLow: Boolean, percent: Int, charging: Boolean): Boolean = when {
        charging -> false
        percent < LOW_ENTER_PERCENT -> true
        percent >= LOW_LEAVE_PERCENT -> false
        else -> wasLow
    }

    fun criticalBattery(percent: Int, charging: Boolean): Boolean =
        !charging && percent < CRITICAL_PERCENT

    /**
     * The effective profile: the cheaper of the chosen one and each auto cap. With [auto] off
     * the chosen profile applies, but metered limits and the critical battery pause stay.
     */
    fun resolve(chosen: PowerProfile, auto: Boolean, state: PowerState): PowerResolution {
        var profile = chosen
        var reason = PowerReason.CHOSEN
        fun cap(to: PowerProfile, why: PowerReason) {
            if (to > profile) {
                profile = to
                reason = why
            }
        }
        if (auto) {
            if (state.systemSaver) cap(PowerProfile.BATTERY_SAVER, PowerReason.SYSTEM_SAVER)
            if (state.lowBattery) cap(PowerProfile.BATTERY_SAVER, PowerReason.LOW_BATTERY)
            when (state.thermal) {
                Thermal.NORMAL -> Unit
                Thermal.MODERATE -> cap(PowerProfile.BALANCED, PowerReason.THERMAL)
                Thermal.SEVERE -> cap(PowerProfile.BATTERY_SAVER, PowerReason.THERMAL)
            }
        }
        val paused = state.criticalBattery || (auto && state.thermal != Thermal.NORMAL)
        return PowerResolution(
            profile = profile,
            reason = reason,
            backgroundPaused = paused,
            metered = state.metered,
            charging = state.charging,
            chargeBoost = state.charging && !state.metered && !paused
        )
    }
}
