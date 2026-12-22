/*
 * Waveforms.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import android.content.Context
import android.media.MediaCodec
import android.media.MediaExtractor
import android.media.MediaFormat
import android.net.Uri
import android.os.Process
import android.os.SystemClock
import androidx.core.net.toUri
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.sqrt
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.lyrics.localAudioUri
import org.moire.ultrasonic.util.FileUtil.getCompleteFile
import org.moire.ultrasonic.util.FileUtil.getPinnedFile
import timber.log.Timber

/**
 * How loud a song is over time, for the player's progress bar. Only songs with a file on the
 * phone have one: nothing is downloaded for it. It listens to [POINTS] short moments instead of
 * the whole song, once per song, and keeps the answer in the cache folder.
 */
class Waveforms(private val context: Context, private val copies: PhoneCopies) {
    private val folder by lazy { File(context.cacheDir, "waveforms").apply { mkdirs() } }

    @Suppress("TooGenericExceptionCaught") // decoders of some phones fail in their own ways
    suspend fun of(track: Track): FloatArray? = withContext(Dispatchers.IO) {
        val key = PhoneCopies.keyOf(track)
        val file = File(folder, FormatUtil.md5Hex(key) ?: return@withContext null)
        try {
            if (file.exists()) return@withContext file.readBytes().toPeaks()
            if (PowerProfiles.resolution().backgroundPaused) return@withContext null
            val uri = source(track, key) ?: return@withContext null
            val started = SystemClock.elapsedRealtime()
            val peaks = quietly { listen(uri) { ensureActive() } } ?: return@withContext null
            Timber.i("Waveform read in %d ms", SystemClock.elapsedRealtime() - started)
            file.writeBytes(peaks.toBytes())
            peaks
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            Timber.i(e, "No waveform for a song")
            null
        }
    }

    /** The music and the screen go first. */
    private inline fun <T> quietly(work: () -> T): T {
        val before = Process.getThreadPriority(Process.myTid())
        Process.setThreadPriority(Process.THREAD_PRIORITY_BACKGROUND)
        try {
            return work()
        } finally {
            Process.setThreadPriority(before)
        }
    }

    private fun source(track: Track, key: String): Uri? {
        localAudioUri(track)?.let { return it }
        return sequenceOf(copies.copy(key)?.path, track.getPinnedFile(), track.getCompleteFile())
            .filterNotNull()
            .map(::File)
            .firstOrNull { it.canRead() }
            ?.toUri()
    }

    private fun listen(uri: Uri, stillWanted: () -> Unit): FloatArray? {
        val extractor = MediaExtractor()
        var codec: MediaCodec? = null
        try {
            extractor.setDataSource(context, uri, null)
            val index = (0 until extractor.trackCount).firstOrNull {
                extractor.getTrackFormat(it).mime()?.startsWith("audio/") == true
            } ?: return null
            val format = extractor.getTrackFormat(index)
            if (!format.containsKey(MediaFormat.KEY_DURATION)) return null
            extractor.selectTrack(index)
            val decoder = MediaCodec.createDecoderByType(format.mime()!!).also { codec = it }
            // Not in real time: the player's own decoder is.
            format.setInteger(MediaFormat.KEY_PRIORITY, 1)
            decoder.configure(format, null, null, 0)
            decoder.start()
            val length = format.getLong(MediaFormat.KEY_DURATION)
            val loudness = FloatArray(POINTS) {
                stillWanted()
                extractor.seekTo(length * it / POINTS, MediaExtractor.SEEK_TO_CLOSEST_SYNC)
                decoder.flush()
                loudnessHere(extractor, decoder)
            }
            return scaled(loudness)
        } finally {
            codec?.release()
            extractor.release()
        }
    }

    private fun MediaFormat.mime() = getString(MediaFormat.KEY_MIME)

    /** Decodes until a few blocks of sound have come out; the first is often silent. */
    private fun loudnessHere(extractor: MediaExtractor, decoder: MediaCodec): Float {
        val info = MediaCodec.BufferInfo()
        var loudest = 0f
        var blocks = 0
        var tries = 0
        while (blocks < BLOCKS && tries++ < MAX_TRIES) {
            feed(extractor, decoder)
            val out = decoder.dequeueOutputBuffer(info, WAIT_US)
            if (out < 0) continue
            if (info.size > 0) {
                val sound = decoder.getOutputBuffer(out)
                if (sound != null) {
                    sound.position(info.offset).limit(info.offset + info.size)
                    loudest = maxOf(loudest, loudness(sound))
                }
                blocks++
            }
            decoder.releaseOutputBuffer(out, false)
        }
        return loudest
    }

    private fun loudness(sound: ByteBuffer): Float {
        val samples = sound.slice().order(ByteOrder.nativeOrder()).asShortBuffer()
        val count = samples.remaining()
        var sum = 0.0
        repeat(count) { samples.get().toDouble().let { sum += it * it } }
        return if (count > 0) sqrt(sum / count).toFloat() else 0f
    }

    private fun feed(extractor: MediaExtractor, decoder: MediaCodec) {
        val index = decoder.dequeueInputBuffer(WAIT_US)
        if (index < 0) return
        val size = decoder.getInputBuffer(index)?.let { extractor.readSampleData(it, 0) } ?: 0
        // At the end of the song: an empty block, because the decoder is used again.
        decoder.queueInputBuffer(index, 0, size.coerceAtLeast(0), extractor.sampleTime, 0)
        extractor.advance()
    }

    companion object {
        const val POINTS = 100
        private const val BLOCKS = 2
        private const val MAX_TRIES = 24
        private const val WAIT_US = 5_000L
        private const val BYTE = 255

        /** The loudest moment is 1; null for a song that is silent throughout. */
        fun scaled(loudness: FloatArray): FloatArray? {
            val most = loudness.maxOrNull()?.takeIf { it > 0f } ?: return null
            return FloatArray(loudness.size) { loudness[it] / most }
        }

        fun FloatArray.toBytes() = ByteArray(size) { (this[it] * BYTE).toInt().toByte() }

        fun ByteArray.toPeaks() = FloatArray(size) { (this[it].toInt() and BYTE) / BYTE.toFloat() }
    }
}
