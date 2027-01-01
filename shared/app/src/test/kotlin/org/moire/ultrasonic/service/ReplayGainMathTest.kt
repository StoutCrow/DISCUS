/*
 * ReplayGainMathTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import kotlin.math.abs
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeTrue
import org.junit.Test

class ReplayGainMathTest {
    private fun near(actual: Float, expected: Float) =
        (abs(actual - expected) < 0.001f).shouldBeTrue()

    @Test
    fun `negative gain lowers the volume by the decibels`() {
        near(replayGainVolume(ReplayGainType.TrackGain, Gain(-6f, 0f)), 0.501f)
        near(replayGainVolume(ReplayGainType.TrackGain, Gain(-20f, 0f)), 0.1f)
    }

    @Test
    fun `positive gain is clamped so it cannot clip`() {
        replayGainVolume(ReplayGainType.TrackGain, Gain(4f, 0f)) shouldBeEqualTo 1f
    }

    @Test
    fun `no gain means full volume`() {
        replayGainVolume(ReplayGainType.TrackGain, null) shouldBeEqualTo 1f
        replayGainVolume(ReplayGainType.AlbumGain, Gain(-5f, 0f)) shouldBeEqualTo 1f
    }

    @Test
    fun `track or album is chosen by the setting, with fallback`() {
        val both = Gain(-10f, -4f)
        near(replayGainVolume(ReplayGainType.TrackGain, both), 0.316f)
        near(replayGainVolume(ReplayGainType.AlbumGain, both), 0.631f)
        near(replayGainVolume(ReplayGainType.AlbumGainWithFallback, Gain(-10f, 0f)), 0.316f)
        near(replayGainVolume(ReplayGainType.TrackGainWithFallback, Gain(0f, -4f)), 0.631f)
        // Without fallback a missing value stays "no change".
        replayGainVolume(ReplayGainType.AlbumGain, Gain(-10f, 0f)) shouldBeEqualTo 1f
    }
}
