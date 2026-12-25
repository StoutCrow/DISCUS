/*
 * SyllablesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.api.subsonic.models.LyricCue
import org.moire.ultrasonic.api.subsonic.models.LyricCueLine
import org.moire.ultrasonic.api.subsonic.models.StructuredLyrics

private typealias ApiLine = org.moire.ultrasonic.api.subsonic.models.LyricLine

class SyllablesTest {
    @Test
    fun `without word times the words share the line's time and none is long`() {
        val parts = LyricLine(1000, "ab cd").syllables(1500)
        parts shouldBeEqualTo listOf(
            Syllable(0, 3, 1000, 1285, isEstimate = true),
            Syllable(3, 5, 1285, 1475, isEstimate = true)
        )
        LyricLine(0, "wonderful").syllables(60_000).single().isLong.shouldBeFalse()
        LyricLine(0, "a").syllables(60_000).any { it.isLong }.shouldBeFalse()
        LyricLine(0, "").syllables(null) shouldBeEqualTo emptyList()
    }

    @Test
    fun `word times cut the line, cover all of it and show long notes`() {
        val line = LyricLine(0, "- Oh no", listOf(LyricWord(2, 500), LyricWord(5, 2500, 2700)))
        val parts = line.syllables(9000)
        parts shouldBeEqualTo listOf(
            Syllable(0, 2, 0, 500),
            Syllable(2, 5, 500, 2500),
            Syllable(5, 7, 2500, 2700)
        )
        parts.map { it.isLong } shouldBeEqualTo listOf(false, true, false)
        parts[1].progress(0) shouldBeEqualTo 0f
        parts[1].progress(1500) shouldBeEqualTo 0.5f
        parts[1].progress(2500) shouldBeEqualTo 1f
    }

    @Test
    fun `the letters of a held note rise in turn, stay up and settle at its end`() {
        heldLetter(0, 4, 0f) shouldBeEqualTo 0f
        (heldLetter(0, 4, 0.2f) > heldLetter(1, 4, 0.2f)).shouldBeTrue()
        heldLetter(0, 4, 0.8f) shouldBeEqualTo 1f
        (0..3).map { heldLetter(it, 4, 1f) } shouldBeEqualTo listOf(0f, 0f, 0f, 0f)
    }

    @Test
    fun `only a line whose last word has an end lingers`() {
        val held = LyricLine(0, "oh", listOf(LyricWord(0, 0, 3000)))
        held.lingersAt(2999).shouldBeTrue()
        held.lingersAt(3000).shouldBeFalse()
        LyricLine(0, "oh", listOf(LyricWord(0, 0))).lingersAt(10).shouldBeFalse()
        LyricLine(0, "oh").lingersAt(10).shouldBeFalse()
    }

    @Test
    fun `an instantaneous word does not divide by zero`() {
        val part = Syllable(0, 1, 100, 100)
        part.progress(99) shouldBeEqualTo 0f
        part.progress(100) shouldBeEqualTo 1f
    }

    @Test
    fun `a stamp after the last word of an LRC line is that word's end`() {
        val line = LrcParser.parse("[00:01.00]<00:01.00>Hel<00:01.50>lo<00:03.50>").lines.single()
        line.text shouldBeEqualTo "Hello"
        line.words shouldBeEqualTo listOf(LyricWord(0, 1000), LyricWord(3, 1500, 3500))
        line.syllables(null).last().isLong.shouldBeTrue()
    }

    @Test
    fun `server word times use byte places and the offset`() {
        // Each of these letters is three bytes long.
        val doc = listOf(
            StructuredLyrics(
                kind = "main",
                synced = true,
                offset = 100,
                line = listOf(ApiLine(2747, "\uB208\uC744 \uB72C")),
                cueLine = listOf(
                    LyricCueLine(
                        0,
                        "\uB208\uC744 \uB72C",
                        listOf(
                            LyricCue(2747, 3018, 0),
                            LyricCue(3018, 3179, 3),
                            LyricCue(3582, 4100, 7)
                        )
                    )
                )
            )
        ).toLyricsDoc()!!
        doc.lines.single().words shouldBeEqualTo listOf(
            LyricWord(0, 2647, 2918),
            LyricWord(1, 2918, 3079),
            LyricWord(3, 3482, 4000)
        )
    }

    @Test
    fun `the main singer's times win and the backing text lights at their end`() {
        val doc = listOf(
            StructuredLyrics(
                synced = true,
                line = listOf(ApiLine(1000, "Hello echo")),
                cueLine = listOf(
                    LyricCueLine(0, "Hello", listOf(LyricCue(1000, 1800, 0))),
                    LyricCueLine(0, "echo", listOf(LyricCue(2000, 2500, 0)))
                )
            )
        ).toLyricsDoc()!!
        doc.lines.single().words shouldBeEqualTo listOf(
            LyricWord(0, 1000, 1800),
            LyricWord(5, 1800, 1800)
        )
    }

    @Test
    fun `a translation is never shown instead of the lyrics`() {
        val translation = StructuredLyrics(
            kind = "translation",
            synced = true,
            line = listOf(ApiLine(0, "Hallo"))
        )
        val main = StructuredLyrics(kind = "main", line = listOf(ApiLine(null, "Hello")))
        listOf(translation, main).toLyricsDoc()!!.lines.single().text shouldBeEqualTo "Hello"
        listOf(translation).toLyricsDoc().shouldBeNull()
    }
}
