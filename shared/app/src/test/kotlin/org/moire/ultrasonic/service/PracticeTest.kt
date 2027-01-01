/*
 * PracticeTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.C
import androidx.media3.common.audio.AudioProcessor
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.sin
import kotlin.math.sqrt
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.lyrics.LyricLine
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.service.Practice.Part
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(application = android.app.Application::class)
class PracticeTest {
    private val processor = VocalsProcessor()

    @After
    fun tearDown() {
        Practice.close()
        Practice.onSong()
    }

    private fun tone(hz: Double, i: Int) = 0.3 * sin(2 * PI * hz * i / RATE)

    private fun sound(seconds: Int, left: (Int) -> Double, right: (Int) -> Double): ShortArray {
        val all = ShortArray(seconds * RATE * 2)
        for (i in 0 until all.size / 2) {
            all[i * 2] = (left(i) * Short.MAX_VALUE).toInt().toShort()
            all[i * 2 + 1] = (right(i) * Short.MAX_VALUE).toInt().toShort()
        }
        return all
    }

    private fun start() {
        processor.configure(AudioProcessor.AudioFormat(RATE, 2, C.ENCODING_PCM_16BIT))
        processor.flush(AudioProcessor.StreamMetadata.DEFAULT)
    }

    /** What comes out, given in pieces as the player does. */
    private fun play(sound: ShortArray, end: Boolean = true): ShortArray {
        val out = ArrayList<Short>()
        fun take() = processor.output.order(ByteOrder.nativeOrder()).asShortBuffer().let {
            while (it.hasRemaining()) out += it.get()
        }
        for (from in sound.indices step PIECE) {
            val piece = sound.copyOfRange(from, minOf(from + PIECE, sound.size))
            val buffer = ByteBuffer.allocateDirect(piece.size * 2).order(ByteOrder.nativeOrder())
            buffer.asShortBuffer().put(piece)
            processor.queueInput(buffer)
            take()
        }
        if (end) {
            processor.queueEndOfStream()
            take()
        }
        return out.toShortArray()
    }

    /** How strong [hz] is in one channel, in a second near the end; the very end is less clean. */
    private fun ShortArray.level(hz: Double, channel: Int): Double {
        var re = 0.0
        var im = 0.0
        val from = size / 2 - RATE - CenterCut.SIZE
        for (i in from until from + RATE) {
            val sample = this[i * 2 + channel] / Short.MAX_VALUE.toDouble()
            re += sample * sin(2 * PI * hz * i / RATE)
            im += sample * sin(2 * PI * hz * i / RATE + PI / 2)
        }
        return 2 * sqrt(re * re + im * im) / RATE
    }

    @Test
    fun `off, the sound goes through as it is`() {
        val song = sound(1, { tone(440.0, it) }, { tone(880.0, it) })
        start()
        assertArrayEquals(song, play(song))
    }

    @Test
    fun `the middle goes, and the sides and the bass stay`() {
        val middle = { i: Int -> tone(440.0, i) + tone(60.0, i) }
        val song = sound(4, { middle(it) + tone(1500.0, it) }, middle)
        Practice.open()
        Practice.setVocals(0)
        start()
        val out = play(song)
        assertEquals("As long as before", song.size, out.size)
        assertTrue(song.level(440.0, 1) > 0.29)
        assertTrue("${out.level(440.0, 1)}", out.level(440.0, 1) < 0.01)
        assertTrue("${out.level(440.0, 0)}", out.level(440.0, 0) < 0.01)
        assertEquals(0.3, out.level(1500.0, 0), 0.01)
        assertEquals(0.3, out.level(60.0, 1), 0.01)
        assertEquals(true, Practice.sides.value)
    }

    @Test
    fun `at full vocals nothing changes`() {
        val song = sound(2, { tone(440.0, it) }, { tone(440.0, it) + tone(900.0, it) })
        Practice.open()
        start()
        val out = play(song)
        assertEquals(song.size, out.size)
        assertTrue(song.indices.all { abs(song[it] - out[it]) <= 2 })
    }

    @Test
    fun `a mono song stays whole and is told`() {
        val song = sound(4, { tone(440.0, it) }, { tone(440.0, it) })
        Practice.open()
        Practice.setVocals(0)
        start()
        assertEquals(0.3, play(song).level(440.0, 0), 0.01)
        assertEquals(false, Practice.sides.value)
        // The next song can be another matter.
        Practice.onSong()
        start()
        play(sound(1, { tone(440.0, it) }, { 0.0 }))
        assertEquals(true, Practice.sides.value)
    }

    @Test
    fun `closing it in a song loses nothing`() {
        val song = sound(1, { tone(440.0, it) }, { tone(700.0, it) })
        Practice.open()
        start()
        val first = play(song, end = false)
        Practice.close()
        assertEquals(2 * song.size, first.size + play(song).size)
    }

    private val doc = LyricsDoc(
        listOf(
            LyricLine(10_000, "One"),
            LyricLine(15_000, "Two"),
            LyricLine(15_000, "(two)"),
            LyricLine(20_000, "\u2022 \u2022 \u2022"),
            LyricLine(30_000, "Three")
        ),
        synced = true
    )

    @Test
    fun `finds the line that is sung, or the next one`() {
        fun at(ms: Long) = Practice.lineAt(doc, ms, durationMs = 40_000)
        assertEquals(Part(9_850, 14_850), at(0))
        assertEquals(Part(9_850, 14_850), at(12_000))
        assertEquals(Part(14_850, 19_850), at(14_850))
        assertEquals("The pause after it is no line", Part(29_850, 39_700), at(22_000))
        assertNull(at(40_000))
        assertNull(Practice.lineAt(doc.copy(synced = false), 0, 40_000))
    }

    @Test
    fun `a part lies in the song and has a length to repeat`() {
        assertEquals(Part(0, 5_000), Practice.fit(-20, 5_000, 60_000))
        assertEquals(Part(1_000, 2_000), Practice.fit(1_000, 1_200, 60_000))
        assertEquals(Part(0, 300_000), Practice.fit(0, 900_000, 1_000_000))
        assertNull(Practice.fit(5_000, 5_000, 60_000))
        assertNull("No room", Practice.fit(59_000, 60_000, 60_000))
    }

    @Test
    fun `the key stays within half an octave`() {
        Practice.open()
        repeat(9) { Practice.moveKey(1) }
        assertEquals(6, Practice.state.value.key)
        assertEquals(1.414f, Practice.pitch, 0.001f)
        Practice.close()
        assertEquals(1f, Practice.pitch, 0f)
    }

    private companion object {
        const val RATE = 44_100
        const val PIECE = 4_608
    }
}
