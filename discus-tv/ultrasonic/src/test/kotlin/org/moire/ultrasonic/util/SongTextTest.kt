/*
 * SongTextTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.moire.ultrasonic.domain.Track

class SongTextTest {
    @Test
    fun `several artists are separated by commas`() {
        assertEquals("A, B, C", SongText.artists("A; B;C"))
        assertEquals("AC/DC", SongText.artists("AC/DC"))
        assertEquals("Earth, Wind & Fire", SongText.artists("Earth, Wind & Fire"))
        assertEquals("", SongText.artists(null))
    }

    @Test
    fun `missing facts leave no gap`() {
        assertEquals("Album \u00B7 2013", SongText.line("Album", SongText.year(2013), " "))
        assertNull(SongText.year(0))
    }

    @Test
    fun `lengths are rounded to minutes`() {
        assertEquals(0L to 1L, SongText.hoursAndMinutes(10))
        assertEquals(0L to 4L, SongText.hoursAndMinutes(216))
        assertEquals(1L to 0L, SongText.hoursAndMinutes(3_599))
        assertEquals(35L to 1L, SongText.hoursAndMinutes(126_060))
    }

    @Test
    fun `a name that servers give to songs without an album is none`() {
        listOf(null, " ", "[Unknown Album]", "Unknown album", "<unknown>").forEach {
            assertEquals(null, SongText.album(it))
        }
        assertEquals("Album of the unknown", SongText.album("Album of the unknown"))
    }

    @Test
    fun `numbers are shown when they put the songs in order`() {
        fun song(number: Int?, disc: Int = 1) =
            Track("$disc$number", track = number, discNumber = disc)
        assertEquals(true, SongText.hasOrder(listOf(song(1), song(2), song(1, disc = 2))))
        assertEquals(false, SongText.hasOrder(listOf(song(1), song(1), song(2))))
        assertEquals(false, SongText.hasOrder(listOf(song(null), song(0))))
    }
}
