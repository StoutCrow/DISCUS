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

    /** How far a beat moves the bar of its tone, once the first seconds are over. */
    private fun travel(gain: Float): Float {
        spectrum.reset()
        val beat = tone(1_000.0).map { it * gain }.toFloatArray()
        val rest = beat.map { it * SOFTER }.toFloatArray()
        val band = loudest(Spectrum(BANDS).read(tone(1_000.0), RATE))
        val levels = (0 until PIECES).map {
            spectrum.read(if (it % 2 == 0) beat else rest, RATE)[band]
        }.takeLast(2)
        return levels.max() - levels.min()
    }

    @Test
    fun `a quiet song moves as much as a loud one`() {
        assertTrue(travel(1f) > 0.5f)
        assertEquals(travel(1f), travel(0.02f), 0.02f)
    }

    @Test
    fun `hiss does not move`() {
        repeat(PIECES) {
            val hiss = tone(1_000.0).map { it * HISS }.toFloatArray()
            assertEquals(0f, spectrum.read(hiss, RATE).max(), 0f)
        }
    }

    private companion object {
        const val PIECES = 400
        const val SOFTER = 0.2f
        const val HISS = 0.0001f
        const val BANDS = 32
        const val RATE = 44_100
    }
}
