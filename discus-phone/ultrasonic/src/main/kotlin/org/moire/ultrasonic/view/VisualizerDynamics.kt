/*
 * VisualizerDynamics.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import kotlin.math.exp
import kotlin.math.pow
import org.moire.ultrasonic.service.SoundLevels

/**
 * Shapes raw spectrum bands into crisp, musical motion with band-specific attack/decay,
 * floating peak-hold caps, and real-time bass/mid/treble + beat-onset detection.
 *
 * Pre-allocates all buffers so [update] performs zero heap allocations per frame.
 */
class VisualizerDynamics(private val bands: Int = SoundLevels.BANDS) {
    val shown = FloatArray(bands)
    val peaks = FloatArray(bands)

    var bass = 0f
        private set
    var mid = 0f
        private set
    var treble = 0f
        private set
    var beat = 0f
        private set

    /** How strongly it answers: 1 is as measured. */
    var gain = 1f

    private var bassEnvelope = 0f

    fun reset() {
        shown.fill(0f)
        peaks.fill(0f)
        bass = 0f
        mid = 0f
        treble = 0f
        beat = 0f
        bassEnvelope = 0f
    }

    fun update(levels: FloatArray?, passedMs: Long) {
        val dt = passedMs.coerceAtLeast(0L)
        if (dt == 0L && levels == null) return

        val peakDecay = part(dt, PEAK_DOWN_MS)
        for (i in 0 until bands) {
            val raw = levels?.getOrNull(i)?.coerceIn(0f, 1f) ?: 0f
            val target = shape(raw)
            val upMs: Float
            val downMs: Float
            when {
                i < BASS_END -> {
                    upMs = BASS_UP_MS
                    downMs = BASS_DOWN_MS
                }

                i < MID_END -> {
                    upMs = MID_UP_MS
                    downMs = MID_DOWN_MS
                }

                else -> {
                    upMs = TREBLE_UP_MS
                    downMs = TREBLE_DOWN_MS
                }
            }
            val rate = part(dt, if (target > shown[i]) upMs else downMs)
            shown[i] += (target - shown[i]) * rate

            if (shown[i] >= peaks[i]) {
                peaks[i] = shown[i]
            } else {
                peaks[i] += (shown[i] - peaks[i]) * peakDecay
            }
        }

        val rawBass = zoneEnergy(levels, 0, BASS_END)
        val rawMid = zoneEnergy(levels, BASS_END, MID_END)
        val rawTreble = zoneEnergy(levels, MID_END, bands)

        bass += (rawBass - bass) * part(dt, if (rawBass > bass) BASS_UP_MS else BASS_DOWN_MS)
        mid += (rawMid - mid) * part(dt, if (rawMid > mid) MID_UP_MS else MID_DOWN_MS)
        treble += (rawTreble - treble) *
            part(dt, if (rawTreble > treble) TREBLE_UP_MS else TREBLE_DOWN_MS)

        // Track a slower bass envelope to isolate punchy drum/beat transients.
        val envMs = if (rawBass > bassEnvelope) ENVELOPE_UP_MS else ENVELOPE_DOWN_MS
        bassEnvelope += (rawBass - bassEnvelope) * part(dt, envMs)

        val delta = rawBass - bassEnvelope
        if (delta > BEAT_THRESHOLD) {
            val impulse = ((delta - BEAT_THRESHOLD) * BEAT_GAIN).coerceIn(0f, 1f)
            val targetBeat = maxOf(beat, impulse)
            beat += (targetBeat - beat) * part(dt, BEAT_UP_MS)
        } else {
            beat += (0f - beat) * part(dt, BEAT_DOWN_MS)
        }
    }

    private fun shape(raw: Float): Float {
        if (raw <= NOISE_FLOOR) return 0f
        val normalized = (raw - NOISE_FLOOR) / (1f - NOISE_FLOOR)
        return (normalized.pow(CURVE) * gain).coerceAtMost(1f)
    }

    private fun zoneEnergy(levels: FloatArray?, from: Int, to: Int): Float {
        if (levels == null || from >= to) return 0f
        var sum = 0f
        var peak = 0f
        val count = to - from
        for (i in from until to) {
            val v = shape(levels.getOrNull(i)?.coerceIn(0f, 1f) ?: 0f)
            sum += v
            if (v > peak) peak = v
        }
        return (sum / count) * AVG_WEIGHT + peak * PEAK_WEIGHT
    }

    private fun part(passed: Long, time: Float): Float =
        if (time <= 0f) 1f else 1f - exp(-passed / time)

    private companion object {
        const val BASS_END = 8
        const val MID_END = 20

        const val BASS_UP_MS = 18f
        const val BASS_DOWN_MS = 115f
        const val MID_UP_MS = 26f
        const val MID_DOWN_MS = 125f
        const val TREBLE_UP_MS = 14f
        const val TREBLE_DOWN_MS = 85f
        const val PEAK_DOWN_MS = 420f

        const val ENVELOPE_UP_MS = 180f
        const val ENVELOPE_DOWN_MS = 420f
        const val BEAT_THRESHOLD = 0.08f
        const val BEAT_GAIN = 3.2f
        const val BEAT_UP_MS = 12f
        const val BEAT_DOWN_MS = 135f

        const val NOISE_FLOOR = 0.025f
        const val CURVE = 1.15f
        const val AVG_WEIGHT = 0.55f
        const val PEAK_WEIGHT = 0.45f
    }
}
