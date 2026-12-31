/*
 * VisualSoundTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv.visual

import kotlin.math.PI
import kotlin.math.sin
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeGreaterThan
import org.amshove.kluent.shouldBeLessThan
import org.junit.Test

class VisualSoundTest {
    private fun tone(spectrum: VisualSpectrum, hz: Double, loudness: Double) {
        for (i in spectrum.window.indices) {
            spectrum.window[i] = (loudness * sin(2 * PI * hz * i / RATE)).toFloat()
        }
        repeat(30) { spectrum.update(1.0 / 30, true, RATE) }
    }

    private fun loudestBand(spectrum: VisualSpectrum) =
        spectrum.levels.indices.maxByOrNull { spectrum.levels[it] }!!

    @Test
    fun `silence moves nothing`() {
        val spectrum = VisualSpectrum()
        tone(spectrum, 1000.0, 0.0)
        spectrum.levels.max() shouldBeEqualTo 0f
        spectrum.beat shouldBeEqualTo 0f
    }

    @Test
    fun `a higher tone lights a higher band, a quiet one as much as a loud one`() {
        val low = VisualSpectrum().also { tone(it, 100.0, 0.8) }
        val high = VisualSpectrum().also { tone(it, 4000.0, 0.8) }
        val quiet = VisualSpectrum().also { tone(it, 4000.0, 0.08) }
        loudestBand(low) shouldBeLessThan loudestBand(high)
        high.levels.max() shouldBeGreaterThan 0.8f
        quiet.levels.max() shouldBeGreaterThan 0.8f
    }

    @Test
    fun `the newest row of the history is the first`() {
        val history = VisualHistory()
        history.advance(0.04, FloatArray(VISUAL_BANDS) { 1f })
        history.pixels[0] shouldBeEqualTo 255.toByte()
        history.pixels[VISUAL_BANDS * 4] shouldBeEqualTo 0.toByte()
    }

    @Test
    fun `light follows too slowly to flash`() {
        val motion = VisualMotion()
        val loud = VisualSpectrum().also { tone(it, 60.0, 1.0) }
        val before = motion.light
        motion.step(0.5, loud, playing = true, calm = false)
        (motion.light - before) shouldBeLessThan 0.21
    }

    @Test
    fun `slow drawing steps down`() {
        val stepper = VisualStepper(3)
        repeat(60) { stepper.add(0.04, 0.04) }
        stepper.level shouldBeEqualTo 1
    }

    @Test
    fun `bass mid and high bands separate cleanly`() {
        val low = VisualSpectrum().also { tone(it, 90.0, 0.8) }
        low.bass shouldBeGreaterThan low.mid
        low.bass shouldBeGreaterThan low.high

        val middle = VisualSpectrum().also { tone(it, 800.0, 0.8) }
        middle.mid shouldBeGreaterThan middle.bass
        middle.mid shouldBeGreaterThan middle.high

        val treble = VisualSpectrum().also { tone(it, 6000.0, 0.8) }
        treble.high shouldBeGreaterThan treble.bass
        treble.high shouldBeGreaterThan treble.mid
    }

    @Test
    fun `kick transient triggers beat detection`() {
        val spectrum = VisualSpectrum()
        // Establish quiet baseline
        tone(spectrum, 1000.0, 0.0)
        // Inject strong 70 Hz kick burst
        for (i in spectrum.window.indices) {
            spectrum.window[i] = (0.95 * sin(2 * PI * 70.0 * i / RATE)).toFloat()
        }
        spectrum.update(1.0 / 30, true, RATE)
        spectrum.beat shouldBeGreaterThan 0.5f
    }

    @Test
    fun `history packs shimmer into blue channel`() {
        val history = VisualHistory()
        val levels = FloatArray(VISUAL_BANDS) { if (it >= 30) 1f else 0f }
        history.advance(0.04, levels)
        history.pixels[2] shouldBeEqualTo 255.toByte()
        history.pixels[3] shouldBeEqualTo 255.toByte()
    }

    private companion object {
        const val RATE = 44_100
    }
}
