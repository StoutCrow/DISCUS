/*
 * VisualizerDynamicsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.moire.ultrasonic.service.SoundLevels

class VisualizerDynamicsTest {
    private val dynamics = VisualizerDynamics(SoundLevels.BANDS)

    @Test
    fun `null levels decay smoothly to zero`() {
        val loud = FloatArray(SoundLevels.BANDS) { 0.9f }
        repeat(10) { dynamics.update(loud, 16L) }
        assertTrue(dynamics.shown[0] > 0.7f)

        repeat(40) { dynamics.update(null, 16L) }
        assertTrue(dynamics.shown.max() < 0.02f)
        assertTrue(dynamics.bass < 0.02f)
        assertTrue(dynamics.beat < 0.02f)
    }

    @Test
    fun `treble decays faster than bass`() {
        val hit = FloatArray(SoundLevels.BANDS) { 1f }
        repeat(10) { dynamics.update(hit, 16L) }
        val bassBefore = dynamics.shown[2]
        val trebleBefore = dynamics.shown[28]
        assertTrue(bassBefore > 0.8f && trebleBefore > 0.8f)

        val silence = FloatArray(SoundLevels.BANDS)
        repeat(6) { dynamics.update(silence, 16L) }
        assertTrue(
            "Treble should decay faster than bass: treble=${dynamics.shown[28]} bass=${dynamics.shown[2]}",
            dynamics.shown[28] < dynamics.shown[2]
        )
    }

    @Test
    fun `peaks hold above falling bars`() {
        val hit = FloatArray(SoundLevels.BANDS) { 0.95f }
        repeat(8) { dynamics.update(hit, 16L) }
        val peakAtHit = dynamics.peaks[4]

        val silence = FloatArray(SoundLevels.BANDS)
        repeat(6) { dynamics.update(silence, 16L) }
        assertTrue(dynamics.peaks[4] > dynamics.shown[4] + 0.1f)
        assertTrue(dynamics.peaks[4] < peakAtHit)
    }

    @Test
    fun `beat onset spikes on sudden bass kick and decays`() {
        val quiet = FloatArray(SoundLevels.BANDS) { 0.05f }
        repeat(15) { dynamics.update(quiet, 16L) }
        assertEquals(0f, dynamics.beat, 0.05f)

        val kick = FloatArray(SoundLevels.BANDS) { if (it < 6) 0.95f else 0.1f }
        repeat(2) { dynamics.update(kick, 16L) }
        val beatPeak = dynamics.beat
        assertTrue("Beat should spike on kick: $beatPeak", beatPeak > 0.3f)

        repeat(25) { dynamics.update(quiet, 16L) }
        assertTrue(
            "Beat should decay after kick: ${dynamics.beat}",
            dynamics.beat < beatPeak * 0.25f
        )
    }

    @Test
    fun `reset clears all bands and energies`() {
        val hit = FloatArray(SoundLevels.BANDS) { 0.9f }
        repeat(10) { dynamics.update(hit, 16L) }
        dynamics.reset()

        assertEquals(0f, dynamics.shown.max(), 0f)
        assertEquals(0f, dynamics.peaks.max(), 0f)
        assertEquals(0f, dynamics.bass, 0f)
        assertEquals(0f, dynamics.mid, 0f)
        assertEquals(0f, dynamics.treble, 0f)
        assertEquals(0f, dynamics.beat, 0f)
    }
}
