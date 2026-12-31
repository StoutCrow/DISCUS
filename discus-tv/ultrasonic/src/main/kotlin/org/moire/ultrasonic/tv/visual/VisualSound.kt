/*
 * VisualSound.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

@file:Suppress("MagicNumber") // the numbers of the PC's visualizers, see docs/visualizers.md

package org.moire.ultrasonic.tv.visual

import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.log10
import kotlin.math.log2
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.sin
import kotlin.math.sqrt

const val VISUAL_BANDS = 48
const val VISUAL_ROWS = 128
const val ROWS_PER_SECOND = 30.0

/**
 * 48 bands from 40 Hz to 16 kHz, each 0 to 1, three broad bands and a beat. The loudest band
 * of the last seconds counts as full, so that a quiet song moves as much as a loud one.
 * The same as the PC's.
 */
class VisualSpectrum {
    val window = FloatArray(SIZE)
    val levels = FloatArray(VISUAL_BANDS)
    var bass = 0f
        private set
    var mid = 0f
        private set
    var high = 0f
        private set

    /** 1 on a kick, falling back to 0 in about 0.3 s. */
    var beat = 0f
        private set

    private val real = DoubleArray(SIZE)
    private val imaginary = DoubleArray(SIZE)
    private val fade = DoubleArray(SIZE) { 0.5 - 0.5 * cos(2 * PI * it / (SIZE - 1)) }
    private val db = DoubleArray(VISUAL_BANDS)
    private val beats = Beats()
    private val lows = DoubleArray(8)
    private var reference = LOUDEST
    private var rate = 44_100

    /** [sampleRate] 0: nothing new was heard, so the last [window] is measured again. */
    fun update(seconds: Double, playing: Boolean, sampleRate: Int) {
        val dt = seconds.coerceIn(0.001, 0.1)
        if (sampleRate > 0) rate = sampleRate
        var loudest = -200.0
        if (playing) {
            transform()
            loudest = measure()
        }
        // Follows a louder passage at once, a quieter one over some seconds.
        if (loudest > SILENCE) {
            val next = if (loudest > reference) {
                loudest
            } else {
                reference + (loudest - reference) * min(1.0, dt / RELEASE)
            }
            reference = max(QUIETEST, next)
        }
        move(dt, playing, loudest)
        beat = max(0f, beat - (dt * 3.5).toFloat())
        if (playing) listenForBeat(dt, loudest)
    }

    private fun measure(): Double {
        var loudest = -200.0
        for (band in 0 until VISUAL_BANDS) {
            val from = MIN_HZ * (MAX_HZ / MIN_HZ).pow(band.toDouble() / VISUAL_BANDS)
            val to = MIN_HZ * (MAX_HZ / MIN_HZ).pow((band + 1.0) / VISUAL_BANDS)
            val low = (from * SIZE / rate).toInt().coerceIn(1, SIZE / 2 - 2)
            val top = max((to * SIZE / rate).toInt(), low + 1).coerceIn(low + 1, SIZE / 2 - 1)
            var peak = 0.0
            for (k in low..top) peak = max(peak, hypot(real[k], imaginary[k]))
            // Highs are quieter in music: lift them.
            val tilt = 4.5 * log2(sqrt(from * to) / 1000.0)
            db[band] = 20 * log10(4 * peak / SIZE + 1e-9) + tilt
            loudest = max(loudest, db[band])
        }
        return loudest
    }

    private fun move(dt: Double, playing: Boolean, loudest: Double) {
        val riseBass = min(1.0, dt * 36).toFloat()
        val riseMid = min(1.0, dt * 30).toFloat()
        val riseHigh = min(1.0, dt * 38).toFloat()
        val fallBass = min(1.0, dt * if (playing) 8.5 else 12.0).toFloat()
        val fallMid = min(1.0, dt * if (playing) 9.5 else 12.0).toFloat()
        val fallHigh = min(1.0, dt * if (playing) 13.0 else 14.0).toFloat()
        val sums = DoubleArray(3)
        val peaks = DoubleArray(3)
        val counts = IntArray(3)
        for (band in 0 until VISUAL_BANDS) {
            val target = if (playing && loudest > SILENCE) {
                ((db[band] - reference + 44) / 48).coerceIn(0.0, 1.0).toFloat()
            } else {
                0f
            }
            val hz = MIN_HZ * (MAX_HZ / MIN_HZ).pow((band + 0.5) / VISUAL_BANDS)
            val part = if (hz < 160) {
                0
            } else if (hz < 2200) {
                1
            } else {
                2
            }
            val rise = when (part) {
                0 -> riseBass
                1 -> riseMid
                else -> riseHigh
            }
            val fall = when (part) {
                0 -> fallBass
                1 -> fallMid
                else -> fallHigh
            }
            val now = levels[band]
            val next = now + (target - now) * if (target > now) rise else fall
            levels[band] = next
            sums[part] += next.toDouble()
            peaks[part] = max(peaks[part], next.toDouble())
            counts[part]++
        }
        val bassTarget = (0.65 * (sums[0] / max(1, counts[0])) + 0.35 * peaks[0]).toFloat()
        val midTarget = (0.65 * (sums[1] / max(1, counts[1])) + 0.35 * peaks[1]).toFloat()
        val highTarget = (0.60 * (sums[2] / max(1, counts[2])) + 0.40 * peaks[2]).toFloat()
        bass += (bassTarget - bass) * if (bassTarget > bass) riseBass else fallBass
        mid += (midTarget - mid) * if (midTarget > mid) riseMid else fallMid
        high += (highTarget - high) * if (highTarget > high) riseHigh else fallHigh
    }

    private fun listenForBeat(dt: Double, loudest: Double) {
        var rise = 0.0
        var level = 0.0
        for (k in 1 until lows.size) {
            // Weight kick-drum range (45-120 Hz, bins 2..5) more strongly than sub/upper edge.
            val weight = if (k in 2..5) 1.35 else 0.75
            val amplitude = 4 * hypot(real[k], imaginary[k]) / SIZE
            rise += max(0.0, amplitude - lows[k]) * weight
            lows[k] = amplitude
            level += amplitude * weight
        }
        val gain = 10.0.pow((LOUDEST - reference).coerceIn(0.0, 32.0) / 20)
        if (loudest > SILENCE && beats.add(dt, rise * gain, level * gain)) beat = 1f
    }

    private fun transform() {
        val bits = Integer.numberOfTrailingZeros(SIZE)
        for (i in 0 until SIZE) {
            val from = Integer.reverse(i) ushr (Integer.SIZE - bits)
            real[i] = window[from] * fade[from]
            imaginary[i] = 0.0
        }
        var half = 1
        while (half < SIZE) {
            for (k in 0 until half) {
                val c = cos(PI * k / half)
                val s = -sin(PI * k / half)
                for (a in k until SIZE step 2 * half) {
                    val b = a + half
                    val re = real[b] * c - imaginary[b] * s
                    val im = real[b] * s + imaginary[b] * c
                    real[b] = real[a] - re
                    imaginary[b] = imaginary[a] - im
                    real[a] += re
                    imaginary[a] += im
                }
            }
            half *= 2
        }
    }

    companion object {
        const val SIZE = 2048
        private const val MIN_HZ = 40.0
        private const val MAX_HZ = 16_000.0
        private const val LOUDEST = -10.0
        private const val QUIETEST = -42.0
        private const val SILENCE = -66.0
        private const val RELEASE = 5.0
    }
}

/** Finds kicks from how much the low end rises, against the last second and a half. */
class Beats {
    private class Past(val dt: Double, val flux: Double, val level: Double)

    private val past = ArrayDeque<Past>()
    private var span = 0.0
    private var since = GAP

    fun add(dt: Double, flux: Double, level: Double): Boolean {
        since += dt
        val mean = if (past.isEmpty()) 0.0 else past.sumOf { it.flux } / past.size
        val loud = if (past.isEmpty()) 0.0 else past.sumOf { it.level } / past.size
        val spread = if (past.isEmpty()) {
            0.0
        } else {
            sqrt(past.sumOf { (it.flux - mean) * (it.flux - mean) } / past.size)
        }
        val beat = since >= GAP && flux > FLOOR && flux > mean + 1.35 * spread && flux > 0.08 * loud
        if (beat) since = 0.0
        past.addLast(Past(dt, flux, level))
        span += dt
        while (span > HISTORY && past.size > 1) span -= past.removeFirst().dt
        return beat
    }

    private companion object {
        const val HISTORY = 1.5
        const val GAP = 0.20
        const val FLOOR = 0.015
    }
}

/**
 * The last four seconds as a small picture: 48 bands across, 128 moments down, the newest first.
 * Red is the level, green how much stronger the low notes are than lately (128: the same).
 */
class VisualHistory {
    val pixels = ByteArray(STRIDE * VISUAL_ROWS)

    /** Rows added so far, with the part of the next that has passed. */
    var count = 0.0
        private set
    private var low = 0.0
    private var swell = 0.0
    private var lately = 0.0

    /** True when [pixels] changed. */
    fun advance(dt: Double, levels: FloatArray): Boolean {
        val before = count.toLong()
        count += dt * ROWS_PER_SECOND
        val rows = min(VISUAL_ROWS.toLong(), count.toLong() - before).toInt()
        repeat(rows) { add(levels) }
        return rows > 0
    }

    private fun add(levels: FloatArray) {
        val lows = (levels[1] + levels[4] + 0.7 * levels[9]) / 2.7
        low += 0.38 * (lows.coerceIn(0.0, 1.0) - low)
        swell += 0.38 * (low - swell)
        lately += 0.06 * (swell - lately)
        pixels.copyInto(pixels, STRIDE, 0, STRIDE * (VISUAL_ROWS - 1))
        val wave = (255 * (0.5 + 1.25 * (swell - lately)).coerceIn(0.0, 1.0)).toInt().toByte()
        var highSum = 0f
        for (b in 30 until VISUAL_BANDS) highSum += levels[b]
        val shimmer = (255 * (highSum / (VISUAL_BANDS - 30)).coerceIn(0f, 1f)).toInt().toByte()
        for (b in 0 until VISUAL_BANDS) {
            // A little of the neighbours, so that shapes made of the bands are rounded.
            val v = (
                levels[max(0, b - 1)] + 2 * levels[b] + levels[min(VISUAL_BANDS - 1, b + 1)]
                ) / 4
            pixels[b * 4] = (255 * v.coerceIn(0f, 1f)).toInt().toByte()
            pixels[b * 4 + 1] = wave
            pixels[b * 4 + 2] = shimmer
            pixels[b * 4 + 3] = 255.toByte()
        }
    }

    private companion object {
        const val STRIDE = VISUAL_BANDS * 4
    }
}

/** What the sound does to a visual. Only [light] changes the brightness, too slowly to flash. */
class VisualMotion {
    /** A clock that runs faster with louder music and stands still when paused. */
    var flow = 0.0
        private set

    /** A beat with its edge taken off. */
    var pulse = 0.0
        private set

    /** How loud it has been lately. */
    var light = 0.4
        private set
    private var going = 0.0

    val still get() = going <= 0 && pulse <= 0

    fun step(dt: Double, sound: VisualSpectrum, playing: Boolean, calm: Boolean) {
        going = (going + (if (playing) dt else -dt) / 1.2).coerceIn(0.0, 1.0)
        val loud = if (calm) 0.4 else 0.5 * sound.bass + 0.3 * sound.mid + 0.2 * sound.high
        light += (loud - light).coerceIn(-LIGHT_PER_SECOND * dt, LIGHT_PER_SECOND * dt)
        val beat = if (playing) sound.beat.toDouble() else 0.0
        pulse = if (calm) 0.0 else pulse + (beat - pulse).coerceIn(-3.6 * dt, 14 * dt)
        flow += dt * going * if (calm) 0.35 else 0.3 + 1.45 * light + 0.35 * pulse
    }

    companion object {
        const val LIGHT_PER_SECOND = 0.4
    }
}

/**
 * Steps the picture down while frames cost too much, and back up after a good while.
 * [levels] steps below the best.
 */
class VisualStepper(private val levels: Int) {
    var level = 0
        private set
    private var sum = 0.0
    private var count = 0
    private var fast = 0.0
    private var wait = FIRST_WAIT

    /** [cost]: the seconds one frame took to draw; [gap]: the seconds since the one before. */
    fun add(cost: Double, gap: Double): Boolean {
        sum += cost
        count++
        fast += gap
        if (count < FRAMES) return false
        val average = sum / count
        sum = 0.0
        count = 0
        return when {
            average > SLOW && level < levels -> {
                level++
                wait = min(wait * 2, LONGEST_WAIT)
                fast = 0.0
                true
            }

            average > FAST -> {
                fast = 0.0
                false
            }

            level > 0 && fast >= wait -> {
                level--
                fast = 0.0
                true
            }

            else -> false
        }
    }

    private companion object {
        const val FRAMES = 60
        const val SLOW = 0.025
        const val FAST = 0.012
        const val FIRST_WAIT = 20.0
        const val LONGEST_WAIT = 320.0
    }
}
