/*
 * PowerGate.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/**
 * The only way a worker, receiver or timer decides to start. User-started and free work always
 * passes; background work follows its [FeatureRule] under the current [PowerResolution].
 */
object PowerGate {
    fun allows(id: FeatureId, resolution: PowerResolution): Boolean {
        val rule = ruleOf(id)
        if (rule.cost != Cost.BACKGROUND) return true
        if (resolution.backgroundPaused) return false
        val profile = if (resolution.chargeBoost) PowerProfile.PERFORMANCE else resolution.profile
        return profile !in rule.disabledIn &&
            !(resolution.metered && profile in rule.unmeteredIn) &&
            (resolution.charging || profile !in rule.chargingIn)
    }
}

/**
 * The live power profile: the chosen one ([PowerSettings]), lowered by the auto rules from
 * [PowerMonitor]. Screens and services read [ui] and [allows]; none of them asks which mode,
 * which profile or whether the battery is low.
 */
object PowerProfiles {
    val chosen: PowerProfile get() = PowerProfile.parse(PowerSettings.profile)

    fun resolution(): PowerResolution =
        PowerRules.resolve(chosen, PowerSettings.auto, PowerMonitor.state.value)

    /** The [UiMode]'s values, capped by the effective profile. */
    fun ui(): UiProfile = UiModes.profile.cappedBy(resolution().profile.budget)

    fun allows(id: FeatureId): Boolean = PowerGate.allows(id, resolution())
}
