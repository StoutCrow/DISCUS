/*
 * SimpleModeParityTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.moire.ultrasonic.view.RoundedCoverView
import org.moire.ultrasonic.view.analog.AnalogLook
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@RunWith(RobolectricTestRunner::class)
class SimpleModeParityTest {
    @Test
    fun `analog decks are gated behind complex mode`() {
        val context = bootstrapTestUApp()
        val keys = mapOf(
            R.string.setting_key_ui_mode to "uiMode",
            R.string.setting_key_ui_mode_simple to "simple"
        )
        whenever(context.getString(any())).thenAnswer {
            keys[it.arguments[0] as Int] ?: it.arguments[0].toString()
        }

        StageSettings.analog = true
        StageSettings.look = AnalogLook.VINYL

        UiModes.set(UiMode.SIMPLE)
        StageSettings.lookNow.shouldBeNull()
        StageSettings.resolveLook(1980).shouldBeNull()

        UiModes.set(UiMode.COMPLEX)
        StageSettings.lookNow shouldBeEqualTo AnalogLook.VINYL
        StageSettings.resolveLook(1980) shouldBeEqualTo AnalogLook.VINYL

        UiModes.set(UiMode.SIMPLE)
        StageSettings.analog = false
    }

    @Test
    fun `rounded cover view supports sharp zero-dp corners for simple mode`() {
        val cover = RoundedCoverView(RuntimeEnvironment.getApplication(), null)
        cover.cornerDp shouldBeEqualTo RoundedCoverView.DEFAULT_CORNER_DP

        cover.cornerDp = 0f
        cover.cornerDp shouldBeEqualTo 0f
    }
}
