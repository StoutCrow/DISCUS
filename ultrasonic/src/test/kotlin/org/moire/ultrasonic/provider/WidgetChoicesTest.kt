/*
 * WidgetChoicesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.moire.ultrasonic.lyrics.LyricLine
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.provider.WidgetButton.BACK
import org.moire.ultrasonic.provider.WidgetButton.HEART
import org.moire.ultrasonic.provider.WidgetButton.NEXT
import org.moire.ultrasonic.provider.WidgetButton.PREVIOUS
import org.moire.ultrasonic.provider.WidgetButton.SHUFFLE
import org.moire.ultrasonic.service.WidgetLyrics

class WidgetChoicesTest {
    @Test
    fun `choices survive being saved, also without any button`() {
        listOf(
            WidgetChoices(),
            WidgetChoices(WidgetBackground.COVER, 40, emptySet(), syncing = false, lyrics = true),
            WidgetChoices(WidgetBackground.THEME, 0, WidgetButton.entries.toSet())
        ).forEach { assertEquals(it, WidgetChoices.parse(it.encode())) }
    }

    @Test
    fun `text that is damaged or too see-through gives something usable`() {
        val default = WidgetChoices(WidgetBackground.THEME)
        assertEquals(default, WidgetChoices.parse(null, default))
        assertEquals(default, WidgetChoices.parse("COVER|10", default))
        val odd = WidgetChoices.parse("GONE|100|NEXT,GONE|true|true", default)
        assertEquals(WidgetBackground.THEME, odd.background)
        assertEquals(WidgetChoices.MOST_CLEAR, odd.clear)
        assertEquals(setOf(NEXT), odd.buttons)
    }

    @Test
    fun `the size decides the shape`() {
        assertEquals(WidgetShape.ROW, WidgetShape.of(150, 70))
        assertEquals(WidgetShape.ROW, WidgetShape.of(330, 70))
        assertEquals(WidgetShape.CARD, WidgetShape.of(330, 150))
        // Two and four cells of a Galaxy A11.
        assertEquals(WidgetShape.ROW, WidgetShape.of(186, 121))
        assertEquals(WidgetShape.CARD, WidgetShape.of(373, 121))
        assertEquals(WidgetShape.SQUARE, WidgetShape.of(186, 242))
        assertEquals(WidgetShape.SQUARE, WidgetShape.of(330, 300))
        assertFalse(WidgetShape.hasThirdLine(121))
        assertTrue(WidgetShape.hasThirdLine(150))
        assertFalse(WidgetShape.hasText(WidgetShape.ROW, 150))
        assertTrue(WidgetShape.hasText(WidgetShape.ROW, 330))
        assertTrue(WidgetShape.hasText(WidgetShape.SQUARE, 150))
    }

    @Test
    fun `next stays longest where the buttons do not fit`() {
        val chosen = setOf(SHUFFLE, BACK, HEART, PREVIOUS, NEXT)
        assertEquals(emptySet<WidgetButton>(), WidgetButton.fitting(chosen, -1))
        assertEquals(setOf(NEXT), WidgetButton.fitting(chosen, 1))
        assertEquals(setOf(NEXT, PREVIOUS, HEART), WidgetButton.fitting(chosen, 3))
        assertEquals(chosen, WidgetButton.fitting(chosen, 9))
        assertEquals(0, WidgetShape.ROW.room(250))
        assertEquals(2, WidgetShape.ROW.room(330))
    }

    @Test
    fun `an empty line is a note, and before the first there is nothing`() {
        val words = LyricsDoc(listOf(LyricLine(1000, "One"), LyricLine(2000, "")), synced = true)
        assertNull(WidgetLyrics.textAt(words, -1))
        assertEquals("One", WidgetLyrics.textAt(words, 0))
        assertEquals("\u266A", WidgetLyrics.textAt(words, 1))
    }
}
