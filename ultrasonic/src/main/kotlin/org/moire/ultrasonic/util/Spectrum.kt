/*
 * Spectrum.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.log10
import kotlin.math.pow
import kotlin.math.sin

/** How loud a short piece of sound is in [bands] steps from deep to high, each 0 to 1. */
class Spectrum(private val bands: Int) {
    private val real = FloatArray(SIZE)
    private val imaginary = FloatArray(SIZE)

    // Fades the piece in and out: its cut edges would sound like every pitch at once.
    private val window = FloatArray(SIZE) { (HALF - HALF * cos(2 * PI * it / SIZE)).toFloat() }
    private val cosines = FloatArray(SIZE / 2) { cos(2 * PI * it / SIZE).toFloat() }
    private val sines = FloatArray(SIZE / 2) { -sin(2 * PI * it / SIZE).toFloat() }

    /** [sound]: [SIZE] samples between -1 and 1, [rate] of them a second. */
    fun read(sound: FloatArray, rate: Int): FloatArray {
        for (i in 0 until SIZE) {
            val from = Integer.reverse(i) ushr (Integer.SIZE - BITS)
            real[i] = sound[from] * window[from]
            imaginary[i] = 0f
        }
        transform()
        return FloatArray(bands) { band ->
            val low = bin(band, rate)
            val high = bin(band + 1, rate).coerceAtLeast(low + 1)
            var peak = 0f
            for (i in low until high) peak = maxOf(peak, hypot(real[i], imaginary[i]))
            // Music has less energy the higher it gets, but does not sound that way.
            level(peak * FULL_SCALE / SIZE, LIFT_DB * band / bands)
        }
    }

    private fun bin(band: Int, rate: Int): Int {
        val pitch = LOWEST_HZ * (HIGHEST_HZ / LOWEST_HZ).pow(band.toFloat() / bands)
        return (pitch * SIZE / rate).toInt().coerceIn(1, SIZE / 2 - 1)
    }

    private fun level(loudness: Float, lift: Float): Float {
        val decibels = DECIBELS * log10(loudness.coerceAtLeast(SILENCE)) + lift
        return ((decibels - QUIET_DB) / (LOUD_DB - QUIET_DB)).coerceIn(0f, 1f)
    }

    /** The fast Fourier transform; the input is already in bit-reversed order. */
    private fun transform() {
        var half = 1
        while (half < SIZE) {
            val stride = SIZE / (2 * half)
            for (start in 0 until SIZE step 2 * half) {
                for (k in 0 until half) join(start + k, start + k + half, k * stride)
            }
            half *= 2
        }
    }

    private fun join(a: Int, b: Int, turn: Int) {
        val re = real[b] * cosines[turn] - imaginary[b] * sines[turn]
        val im = real[b] * sines[turn] + imaginary[b] * cosines[turn]
        real[b] = real[a] - re
        imaginary[b] = imaginary[a] - im
        real[a] += re
        imaginary[a] += im
    }

    companion object {
        private const val BITS = 10

        /** Samples in a piece: 23 ms of a CD. */
        const val SIZE = 1 shl BITS
        private const val HALF = 0.5

        // A full scale tone comes out of the window and the transform as SIZE / 4.
        private const val FULL_SCALE = 4f
        private const val LOWEST_HZ = 50f
        private const val HIGHEST_HZ = 12_000f
        private const val SILENCE = 1e-6f
        private const val DECIBELS = 20
        private const val QUIET_DB = -52f
        private const val LOUD_DB = -8f
        private const val LIFT_DB = 16f
    }
}
