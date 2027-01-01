/*
 * PowerGateTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.moire.ultrasonic.util.PowerProfile.BALANCED
import org.moire.ultrasonic.util.PowerProfile.BATTERY_SAVER
import org.moire.ultrasonic.util.PowerProfile.PERFORMANCE
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class PowerGateTest {
    private fun resolve(profile: PowerProfile, state: PowerState = PowerState()) =
        PowerRules.resolve(profile, auto = true, state)

    @Test
    fun `every background rule has a constraint`() {
        FeatureId.entries.map { ruleOf(it) }.filter { it.cost == Cost.BACKGROUND }
            .forEach { it.hasConstraints.shouldBeTrue() }
    }

    @Test
    fun `user actions pass even when background work is paused`() {
        val paused = resolve(BATTERY_SAVER, PowerState(criticalBattery = true, metered = true))
        PowerGate.allows(FeatureId.RATING_FLUSH, paused).shouldBeTrue()
        FeatureId.entries.filter { ruleOf(it).cost == Cost.BACKGROUND }
            .forEach { PowerGate.allows(it, paused).shouldBeFalse() }
    }

    @Test
    fun `metered limits apply in every profile`() {
        PowerProfile.entries.forEach { profile ->
            val r = resolve(profile, PowerState(metered = true))
            PowerGate.allows(FeatureId.COVER_PREFETCH, r).shouldBeFalse()
            PowerGate.allows(FeatureId.RECONCILE_SYNC, r).shouldBeFalse()
            PowerGate.allows(FeatureId.AUTO_DOWNLOAD, r).shouldBeFalse()
        }
    }

    @Test
    fun `battery saver turns off prefetch and observer and holds scans for a charger`() {
        val saver = resolve(BATTERY_SAVER)
        PowerGate.allows(FeatureId.COVER_PREFETCH, saver).shouldBeFalse()
        PowerGate.allows(FeatureId.LIBRARY_OBSERVER, saver).shouldBeFalse()
        PowerGate.allows(FeatureId.LIBRARY_SCAN, saver).shouldBeFalse()
        PowerGate.allows(FeatureId.SCROBBLE_NOW_PLAYING, saver).shouldBeFalse()
        PowerGate.allows(FeatureId.LIBRARY_SCAN, resolve(BALANCED)).shouldBeTrue()
        PowerGate.allows(FeatureId.COVER_PREFETCH, resolve(BALANCED)).shouldBeTrue()
    }

    @Test
    fun `charging on unmetered gives background work the performance budget`() {
        val boosted = resolve(BATTERY_SAVER, PowerState(charging = true))
        PowerGate.allows(FeatureId.COVER_PREFETCH, boosted).shouldBeTrue()
        PowerGate.allows(FeatureId.NEXT_TRACK_WARM, boosted).shouldBeTrue()
        PowerGate.allows(FeatureId.AUTO_DOWNLOAD, boosted).shouldBeTrue()
        PowerGate.allows(FeatureId.NEXT_TRACK_WARM, resolve(BALANCED)).shouldBeFalse()
        PowerGate.allows(FeatureId.AUTO_DOWNLOAD, resolve(PERFORMANCE)).shouldBeFalse()
    }

    @Test
    fun `unset profile reads balanced and the choice is stored under its own key`() {
        // UiModes and Settings.uiMode are left alone: their cached preferences would leak
        // into UiModeTest. UiModes.set writes only the ui mode key, never this one.
        bootstrapTestUApp()
        PowerProfiles.chosen shouldBeEqualTo BALANCED
        PowerSettings.auto.shouldBeTrue()
        Settings.preferences.contains(PowerSettings.KEY_PROFILE).shouldBeFalse()
        PowerSettings.profile = BATTERY_SAVER.key
        PowerProfiles.chosen shouldBeEqualTo BATTERY_SAVER
        Settings.preferences.getString(PowerSettings.KEY_PROFILE, null) shouldBeEqualTo
            BATTERY_SAVER.key
    }
}
