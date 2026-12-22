/*
 * SpectrumTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import kotlin.math.PI
import kotlin.math.sin
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class SpectrumTest {
    private val spectrum = Spectrum(BANDS)

    private fun tone(hertz: Double) =
        FloatArray(Spectrum.SIZE) { sin(2 * PI * hertz * it / RATE).toFloat() }

    private fun loudest(levels: FloatArray) = levels.indices.maxBy { levels[it] }

    @Test
    fun `silence shows nothing`() {
        val levels = spectrum.read(FloatArray(Spectrum.SIZE), RATE)
        assertEquals(0f, levels.max(), 0f)
    }

    @Test
    fun `a tone shows at its own height`() {
        val deep = spectrum.read(tone(100.0), RATE)
        val middle = spectrum.read(tone(1_000.0), RATE)
        val high = spectrum.read(tone(8_000.0), RATE)
        assertTrue(loudest(deep) < loudest(middle))
        assertTrue(loudest(middle) < loudest(high))
        assertEquals(1f, middle.max(), 0.01f)
        // Far from the tone it is quiet.
        assertEquals(0f, middle.first(), 0.01f)
    }

    private companion object {
        const val BANDS = 32
        const val RATE = 44_100
    }
}
