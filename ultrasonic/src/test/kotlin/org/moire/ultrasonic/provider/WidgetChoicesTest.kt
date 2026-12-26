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
import org.moire.ultrasonic.service.WidgetFeed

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
        assertNull(WidgetFeed.textAt(words, -1))
        assertEquals("One", WidgetFeed.textAt(words, 0))
        assertEquals("\u266A", WidgetFeed.textAt(words, 1))
    }

    @Test
    fun `picks of the other widgets survive, and older widgets have none`() {
        val picks = mapOf("source" to listOf("RECENT", "RANDOM"), "tap" to listOf("OPEN"))
        val choices = WidgetChoices(more = picks)
        assertEquals(choices, WidgetChoices.parse(choices.encode()))
        assertEquals(WidgetChoices(), WidgetChoices.parse(WidgetChoices().encode()))
        val old = WidgetChoices.parse("THEME|20|NEXT|false|true")
        assertEquals(20, old.clear)
        assertEquals(true, old.lyrics)
        assertEquals(emptyMap<String, List<String>>(), old.more)
    }

    @Test
    fun `one always stays picked, and the newest pick wins when there are too many`() {
        val source = WidgetOptions.source
        assertEquals(listOf("RECENT", "STARRED"), source.picked(emptyMap()))
        assertEquals(listOf("RECENT"), source.with(listOf("RECENT"), "RECENT", on = false))
        assertEquals(
            listOf("STARRED", "NEWEST", "RANDOM"),
            source.with(listOf("RECENT", "STARRED", "NEWEST"), "RANDOM", on = true)
        )
        assertEquals(listOf("OPEN"), WidgetOptions.tap.with(listOf("PLAY"), "OPEN", on = true))
        assertEquals(listOf("PLAY"), WidgetOptions.tap.picked(mapOf("tap" to listOf("GONE"))))
    }
}
