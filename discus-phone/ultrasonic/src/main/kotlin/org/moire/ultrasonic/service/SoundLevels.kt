/*
 * SoundLevels.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.content.Context
import android.os.SystemClock
import androidx.media3.common.C
import androidx.media3.exoplayer.DefaultRenderersFactory
import androidx.media3.exoplayer.audio.AudioSink
import androidx.media3.exoplayer.audio.DefaultAudioSink
import androidx.media3.exoplayer.audio.TeeAudioProcessor
import java.nio.ByteBuffer
import java.nio.ByteOrder
import org.moire.ultrasonic.util.Spectrum

/**
 * What the visualizer shows. The player's own sound passes by here on its way out, so this needs
 * no microphone permission. It is measured only while someone looks ([wanted]).
 *
 * The player fills Android's buffer up to a second before it is heard. Each measurement is kept
 * with the time it will be heard, on a clock that stands still while the music does.
 */
object SoundLevels : TeeAudioProcessor.AudioBufferSink {
    const val BANDS = 32
    private const val KEPT = 64
    private const val AHEAD_MS = 1_000.0
    private const val SILENT_MS = 1_000L
    private const val SECOND_MS = 1_000.0
    private const val SAMPLE_BYTES = 2
    private const val SAMPLE_MAX = 32_768f

    private class Measured(val at: Double, val levels: FloatArray)

    private class Piece(val at: Double, val sound: FloatArray)

    private const val PIECES = 192

    @Volatile
    var wanted = false

    /** The full screen visualizers look too: they want the sound itself, see [heard]. */
    @Volatile
    var soundWanted = false
    private val pieces = ArrayDeque<Piece>()

    /** Faster music is heard in less time than it was made for. */
    @Volatile
    var speed = 1f
    private val measured = ArrayDeque<Measured>()
    private val clock = PlayedClock(SystemClock::elapsedRealtime)
    private val spectrum = Spectrum(BANDS)
    private val piece = FloatArray(Spectrum.SIZE)
    private var filled = 0

    @Volatile
    private var rate = 0
    private var channels = 0
    private var heardAt = 0.0

    @Volatile
    private var passedAt = 0L

    /**
     * False when the sound does not come by here: it is in a form that is not measured, or the
     * audio chip plays it by itself. Sound that is only late still counts as readable.
     */
    val readable get() = rate > 0 && SystemClock.elapsedRealtime() - passedAt < SILENT_MS

    fun setPlaying(playing: Boolean) = synchronized(measured) { clock.run(playing) }

    /** The levels that are heard now, or null when nothing was measured for this moment. */
    fun now(): FloatArray? = synchronized(measured) {
        val time = clock.now()
        while (measured.size > 1 && measured[1].at <= time) measured.removeFirst()
        measured.firstOrNull()?.takeIf { it.at <= time }?.levels
    }

    /**
     * Moves what has been heard since the last call into the end of [window], whose length is a
     * multiple of [Spectrum.SIZE]. Its sample rate, or 0 when nothing new was heard.
     */
    fun heard(window: FloatArray): Int = synchronized(measured) {
        val time = clock.now()
        var found = 0
        while (pieces.isNotEmpty() && pieces.first().at <= time) {
            val sound = pieces.removeFirst().sound
            window.copyInto(window, 0, sound.size)
            sound.copyInto(window, window.size - sound.size)
            found = rate
        }
        found
    }

    /** A new song or a jump: what was on its way is not heard any more. */
    override fun flush(sampleRateHz: Int, channelCount: Int, encoding: Int) {
        synchronized(measured) {
            measured.clear()
            pieces.clear()
        }
        rate = if (encoding == C.ENCODING_PCM_16BIT) sampleRateHz else 0
        channels = channelCount
        filled = 0
        heardAt = 0.0
        spectrum.reset()
    }

    override fun handleBuffer(buffer: ByteBuffer) {
        if (rate <= 0 || channels <= 0) return
        passedAt = SystemClock.elapsedRealtime()
        val now = synchronized(measured) { clock.now() }
        // After a gap the sound is heard at once; it is never further away than the buffer.
        heardAt = heardAt.coerceIn(now, now + AHEAD_MS)
        val sound = buffer.order(ByteOrder.LITTLE_ENDIAN).asShortBuffer()
        val frames = buffer.remaining() / (SAMPLE_BYTES * channels)
        if (!wanted && !soundWanted) {
            filled = 0
            heardAt += frames * SECOND_MS / (rate * speed)
            return
        }
        repeat(frames) {
            var sum = 0
            repeat(channels) { sum += sound.get() }
            piece[filled++] = sum / (channels * SAMPLE_MAX)
            if (filled == piece.size) measure()
        }
    }

    private fun measure() {
        val levels = if (wanted) spectrum.read(piece, rate) else null
        val sound = if (soundWanted) piece.copyOf() else null
        synchronized(measured) {
            if (levels != null) {
                if (measured.size == KEPT) measured.removeFirst()
                measured.addLast(Measured(heardAt, levels))
            }
            if (sound != null) {
                if (pieces.size == PIECES) pieces.removeFirst()
                pieces.addLast(Piece(heardAt, sound))
            }
        }
        heardAt += filled * SECOND_MS / (rate * speed)
        filled = 0
    }
}

/** How long music has played, in ms. */
class PlayedClock(private val time: () -> Long) {
    private var played = 0L
    private var since: Long? = null

    fun now(): Double = (played + (since?.let { time() - it } ?: 0L)).toDouble()

    fun run(on: Boolean) {
        if (on == (since != null)) return
        played = now().toLong()
        since = if (on) time() else null
    }
}

/** The player's usual parts, with [SoundLevels] listening to the sound. */
class ListeningRenderersFactory(context: Context) : DefaultRenderersFactory(context) {
    override fun buildAudioSink(
        context: Context,
        enableFloatOutput: Boolean,
        enableAudioOutputPlaybackParameters: Boolean
    ): AudioSink = DefaultAudioSink.Builder(context)
        .setEnableFloatOutput(enableFloatOutput)
        .setEnableAudioOutputPlaybackParameters(enableAudioOutputPlaybackParameters)
        .setAudioProcessors(arrayOf(VocalsProcessor(), TeeAudioProcessor(SoundLevels)))
        .build()
}
