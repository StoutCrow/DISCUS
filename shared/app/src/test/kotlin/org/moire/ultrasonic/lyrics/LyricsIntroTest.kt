/*
 * LyricsIntroTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.lyrics

import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Test

class LyricsIntroTest {
    private fun song(start: Long, synced: Boolean = true) =
        LyricsDoc(listOf(LyricLine(0, ""), LyricLine(start, "Hello")), synced)

    @Test
    fun `dots fill up until the first line`() {
        val doc = song(9_000).withIntro()
        assertEquals(2, doc.lines.size)
        val dots = doc.lines.first()
        assertEquals(listOf(0L, 3_000L, 6_000L), dots.words.map { it.timeMs })
        assertEquals(0f, sungFraction(dots, 9_000, 0), 0f)
        assertEquals(dots.text.length.toFloat(), sungFraction(dots, 9_000, 9_000), 0f)
        assertEquals("Hello", doc.lines[1].text)
    }

    @Test
    fun `no dots for a short intro or plain lyrics`() {
        val short = song(2_000)
        assertSame(short, short.withIntro())
        val plain = song(9_000, synced = false)
        assertSame(plain, plain.withIntro())
    }
}
