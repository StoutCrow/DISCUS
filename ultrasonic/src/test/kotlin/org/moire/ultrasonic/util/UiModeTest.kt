/*
 * UiModeTest.kt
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
import org.mockito.kotlin.any
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.robolectric.RobolectricTestRunner
import org.robolectric.shadows.ShadowLooper

@RunWith(RobolectricTestRunner::class)
class UiModeTest {
    @Test
    fun `unknown or missing values fall back to simple`() {
        UiMode.parse(null) shouldBeEqualTo UiMode.SIMPLE
        UiMode.parse("") shouldBeEqualTo UiMode.SIMPLE
        UiMode.parse("fancy") shouldBeEqualTo UiMode.SIMPLE
        UiMode.parse("simple") shouldBeEqualTo UiMode.SIMPLE
        UiMode.parse("complex") shouldBeEqualTo UiMode.COMPLEX
    }

    @Test
    fun `simple is light and complex is fancy`() {
        val simple = UiMode.SIMPLE.profile
        val complex = UiMode.COMPLEX.profile

        simple.animations.shouldBeFalse()
        simple.coverColors.shouldBeFalse()
        simple.rowThumbnails.shouldBeFalse()
        simple.progressIntervalMs shouldBeEqualTo 1000L
        complex.animations.shouldBeTrue()
        complex.coverColors.shouldBeTrue()
        complex.rowThumbnails.shouldBeTrue()
        (simple.maxCoverPx < complex.maxCoverPx).shouldBeTrue()
        // Spec: no progress timer faster than 1 Hz in Simple.
        (simple.progressIntervalMs >= 1000L).shouldBeTrue()
    }

    @Test
    fun `default is simple and switching changes the flow without a restart`() {
        val context = bootstrapTestUApp()
        // The bootstrap returns resource ids as strings; these keys need their real text.
        val keys = mapOf(
            R.string.setting_key_ui_mode to "uiMode",
            R.string.setting_key_ui_mode_simple to "simple"
        )
        whenever(context.getString(any())).thenAnswer {
            keys[it.arguments[0] as Int] ?: it.arguments[0].toString()
        }

        UiModes.current shouldBeEqualTo UiMode.SIMPLE

        // Changed behind its back (the Settings screen): the preference listener must notice.
        Settings.uiMode = "complex"
        ShadowLooper.idleMainLooper()
        UiModes.current shouldBeEqualTo UiMode.COMPLEX
        UiModes.profile.animations.shouldBeTrue()

        UiModes.set(UiMode.SIMPLE)
        UiModes.current shouldBeEqualTo UiMode.SIMPLE
        Settings.uiMode shouldBeEqualTo "simple"
    }
}
