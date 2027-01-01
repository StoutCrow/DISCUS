/*
 * CenterCut.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.C
import androidx.media3.common.audio.AudioProcessor
import androidx.media3.common.audio.BaseAudioProcessor
import java.nio.ByteBuffer
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.sin
import kotlin.math.sqrt

/** A Fourier transform of a power of two, in place. */
internal class Fourier(private val size: Int) {
    private val cosines = FloatArray(size / 2) { cos(2 * PI * it / size).toFloat() }
    private val sines = FloatArray(size / 2) { sin(2 * PI * it / size).toFloat() }
    private val order = IntArray(size)

    init {
        for (i in 1 until size) order[i] = (order[i / 2] / 2) or (if (i % 2 == 1) size / 2 else 0)
    }

    fun forward(x: FloatArray, y: FloatArray) {
        for (i in 0 until size) {
            val j = order[i]
            if (j > i) {
                x[i] = x[j].also { x[j] = x[i] }
                y[i] = y[j].also { y[j] = y[i] }
            }
        }
        var half = 1
        while (half < size) {
            for (k in 0 until half) turn(x, y, k, half)
            half *= 2
        }
    }

    private fun turn(x: FloatArray, y: FloatArray, k: Int, half: Int) {
        val c = cosines[k * (size / 2 / half)]
        val s = sines[k * (size / 2 / half)]
        var i = k
        while (i < size) {
            val j = i + half
            val re = x[j] * c + y[j] * s
            val im = y[j] * c - x[j] * s
            x[j] = x[i] - re
            y[j] = y[i] - im
            x[i] += re
            y[i] += im
            i += 2 * half
        }
    }

    /** Not divided by the size. */
    fun back(x: FloatArray, y: FloatArray) = forward(y, x)
}

/**
 * Takes down what both channels share, which is where the singer nearly always is, pitch by pitch,
 * so what sits to one side stays where it was. Bass is left alone. Other sounds in the middle go
 * too, and a voice's echo stays. The same method as in Discus Desktop.
 *
 * Each frame that goes in comes out, in its order; up to [SIZE] of them wait inside.
 */
internal class CenterCut(private val rate: Int) {
    private val fourier = Fourier(SIZE)
    private val raw = Array(2) { FloatArray(SIZE) }
    private val made = Array(2) { FloatArray(SIZE) }
    private val weight = FloatArray(SIZE)
    private val x = FloatArray(SIZE)
    private val y = FloatArray(SIZE)
    private var have = 0
    private var applied = 0f

    /** How much of the middle goes, from 0 to 1. */
    var amount = 0f

    fun reset() {
        have = 0
        made.forEach { it.fill(0f) }
        weight.fill(0f)
        applied = amount
    }

    /** Calls [out] for each frame that is ready. */
    fun put(left: Float, right: Float, out: (Float, Float) -> Unit) {
        raw[0][have] = left
        raw[1][have] = right
        if (++have == SIZE) step(out)
    }

    /** Gives what waits inside. */
    fun drain(out: (Float, Float) -> Unit) {
        handOver(have, out)
        reset()
    }

    /** Where not every window has been over a frame, the song itself fills in: it never dips. */
    private fun handOver(frames: Int, out: (Float, Float) -> Unit) {
        for (i in 0 until frames) {
            val rest = 1 - weight[i]
            out(made[0][i] + raw[0][i] * rest, made[1][i] + raw[1][i] * rest)
        }
    }

    private fun step(out: (Float, Float) -> Unit) {
        applied += (amount - applied).coerceIn(-MOST_CHANGE, MOST_CHANGE)
        for (i in 0 until SIZE) {
            // Left in the real part, right in the imaginary: one transform does both.
            x[i] = raw[0][i] * WINDOW[i]
            y[i] = raw[1][i] * WINDOW[i]
        }
        fourier.forward(x, y)
        for (k in 1 until SIZE / 2) {
            val hz = k * rate.toFloat() / SIZE
            val take = applied * ((hz - BASS_END) / (FULL_FROM - BASS_END)).coerceIn(0f, 1f)
            if (take > 0) cut(k, take)
        }
        fourier.back(x, y)
        for (i in 0 until SIZE) {
            // Four windows lie over each frame, and their squares add up to two.
            val share = WINDOW[i] / 2
            made[0][i] += x[i] * share / SIZE
            made[1][i] += y[i] * share / SIZE
            weight[i] += WINDOW[i] * share
        }
        handOver(HOP, out)
        (raw.asList() + made.asList() + listOf(weight)).forEach {
            it.copyInto(it, 0, HOP, SIZE)
            it.fill(0f, SIZE - HOP, SIZE)
        }
        have -= HOP
    }

    private fun cut(k: Int, take: Float) {
        val m = SIZE - k
        val leftX = (x[k] + x[m]) / 2
        val leftY = (y[k] - y[m]) / 2
        val rightX = (y[k] + y[m]) / 2
        val rightY = (x[m] - x[k]) / 2
        val sumX = leftX + rightX
        val sumY = leftY + rightY
        val sum = sumX * sumX + sumY * sumY
        if (sum <= SILENCE) return
        val diffX = leftX - rightX
        val diffY = leftY - rightY
        // The most that can go from both so that what is left of the two has nothing in common.
        val share = (1 - sqrt((diffX * diffX + diffY * diffY) / sum)) / 2
        if (share <= 0) return
        val goneX = sumX * share * take
        val goneY = sumY * share * take
        x[k] += goneY - goneX
        y[k] -= goneY + goneX
        x[m] -= goneX + goneY
        y[m] += goneY - goneX
    }

    companion object {
        const val SIZE = 4096
        private const val HOP = SIZE / 4
        private const val MOST_CHANGE = 0.25f
        private const val BASS_END = 110f
        private const val FULL_FROM = 200f
        private const val SILENCE = 1e-9f
        private val WINDOW =
            FloatArray(SIZE) { sqrt(0.5 - 0.5 * cos(2 * PI * it / SIZE)).toFloat() }
    }
}

/** Hears whether the two channels ever differ: in a mono song all of it would be the middle. */
internal class SidesCheck(rate: Int, private val say: (Boolean) -> Unit) {
    private val piece = rate / 2
    private var frames = 0
    private var pieces = 0
    private var middle = 0.0
    private var side = 0.0

    /** The song is known by now. */
    var told = false
        private set

    fun reset() {
        told = false
        pieces = 0
        clear()
    }

    private fun clear() {
        frames = 0
        middle = 0.0
        side = 0.0
    }

    fun put(left: Float, right: Float) {
        if (told) return
        middle += (left + right) * (left + right).toDouble()
        side += (left - right) * (left - right).toDouble()
        if (++frames < piece) return
        // 40 dB down is what a lossy file makes of a mono song.
        if (side > QUIET && side > middle * MONO_SHARE) {
            told = true
            say(true)
        } else if (middle > QUIET && ++pieces == PIECES_TO_TELL) {
            told = true
            say(false)
        }
        clear()
    }

    private companion object {
        const val QUIET = 0.01
        const val MONO_SHARE = 1e-4
        const val PIECES_TO_TELL = 6
    }
}

/** Puts [CenterCut] in the player's sound while the user practises. */
class VocalsProcessor(private val practice: Practice = Practice) : BaseAudioProcessor() {
    private var cut: CenterCut? = null
    private var sides: SidesCheck? = null
    private var rate = 0
    private var isCutting = false
    private var built = FloatArray(0)
    private var count = 0
    private val keep: (Float, Float) -> Unit = { left, right ->
        if (count + 2 > built.size) built = built.copyOf(maxOf(built.size * 2, CenterCut.SIZE * 2))
        built[count++] = left
        built[count++] = right
    }

    override fun onConfigure(inputAudioFormat: AudioProcessor.AudioFormat) =
        if (inputAudioFormat.encoding == C.ENCODING_PCM_16BIT &&
            inputAudioFormat.channelCount == 2
        ) {
            inputAudioFormat
        } else {
            AudioProcessor.AudioFormat.NOT_SET
        }

    override fun onFlush(streamMetadata: AudioProcessor.StreamMetadata) {
        // A jump in the same song: it stays as it was, or the voice would come back for a moment.
        if (inputAudioFormat.sampleRate != rate) {
            rate = inputAudioFormat.sampleRate
            cut = null
            sides = SidesCheck(rate, practice::heard)
        }
        cut?.reset()
        isCutting = false
        count = 0
    }

    override fun queueInput(inputBuffer: ByteBuffer) {
        if (!inputBuffer.hasRemaining()) return
        val state = practice.state.value
        if (!state.on && !isCutting) {
            replaceOutputBuffer(inputBuffer.remaining()).put(inputBuffer).flip()
            return
        }
        val cutter = cut ?: CenterCut(inputAudioFormat.sampleRate).also { cut = it }
        val check = sides ?: return
        if (practice.sides.value == null && check.told) check.reset()
        count = 0
        if (!state.on) cutter.drain(keep)
        while (inputBuffer.remaining() >= FRAME_BYTES) {
            val left = inputBuffer.getShort() / SAMPLE_MAX
            val right = inputBuffer.getShort() / SAMPLE_MAX
            if (state.on) {
                check.put(left, right)
                val isStereo = practice.sides.value == true
                cutter.amount = if (isStereo) 1 - state.vocals / Practice.ALL.toFloat() else 0f
                cutter.put(left, right, keep)
            } else {
                keep(left, right)
            }
        }
        isCutting = state.on
        give()
    }

    private fun give() {
        val output = replaceOutputBuffer(count * SAMPLE_BYTES)
        for (i in 0 until count) {
            val sample = (built[i] * SAMPLE_MAX).coerceIn(-SAMPLE_MAX, SAMPLE_MAX - 1)
            output.putShort(Math.round(sample).toShort())
        }
        output.flip()
        count = 0
    }

    override fun onQueueEndOfStream() {
        if (!isCutting) return
        count = 0
        cut?.drain(keep)
        isCutting = false
        give()
    }

    override fun onReset() {
        cut = null
        sides = null
        rate = 0
        built = FloatArray(0)
    }

    private companion object {
        const val SAMPLE_BYTES = 2
        const val FRAME_BYTES = 4
        const val SAMPLE_MAX = 32_768f
    }
}
