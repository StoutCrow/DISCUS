/*
 * WaveformsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.moire.ultrasonic.util.Waveforms.Companion.toBytes
import org.moire.ultrasonic.util.Waveforms.Companion.toPeaks

class WaveformsTest {
    @Test
    fun `the loudest moment fills the bar`() {
        val peaks = Waveforms.scaled(floatArrayOf(100f, 400f, 200f))!!
        assertEquals(listOf(0.25f, 1f, 0.5f), peaks.toList())
    }

    @Test
    fun `silence has no waveform`() {
        assertNull(Waveforms.scaled(FloatArray(4)))
    }

    @Test
    fun `peaks survive being saved`() {
        val peaks = floatArrayOf(0f, 0.3f, 0.7f, 1f)
        val read = peaks.toBytes().toPeaks()
        peaks.indices.forEach { assertEquals(peaks[it], read[it], 0.005f) }
    }
}
