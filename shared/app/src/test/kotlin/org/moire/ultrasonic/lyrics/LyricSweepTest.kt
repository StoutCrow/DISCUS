/*
 * LyricSweepTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test

class LyricSweepTest {
    @Test
    fun `word stamps are kept with their place in the text`() {
        val line = LrcParser.parse("[00:01.00] <00:01.00>Hel<00:01.40>lo <00:02.00>you<00:03.00>")
            .lines.single()
        line.text shouldBeEqualTo "Hello you"
        line.words shouldBeEqualTo listOf(
            LyricWord(0, 1000),
            LyricWord(3, 1400),
            LyricWord(6, 2000, 3000)
        )
    }

    @Test
    fun `word times follow the offset and only the first of repeated stamps`() {
        val lines = LrcParser.parse("[offset:+500]\n[00:02.00][00:10.00]<00:02.00>Hi")
            .lines
        lines[0].words shouldBeEqualTo listOf(LyricWord(0, 1500))
        lines[1].words shouldBeEqualTo emptyList()
    }

    @Test
    fun `word path lights each word in its own time`() {
        val line = LyricLine(
            1000,
            "Hello you",
            listOf(LyricWord(0, 1000), LyricWord(6, 2000))
        )
        sungChars(line, 5000, 500) shouldBeEqualTo 0
        sungChars(line, 5000, 1500) shouldBeEqualTo 3 // half of "Hello "
        sungChars(line, 5000, 2000) shouldBeEqualTo 6
        // The last word runs at most MAX_MS_PER_CHAR a letter: 3 letters by 2270.
        sungChars(line, 5000, 2300) shouldBeEqualTo 9
    }

    @Test
    fun `estimate sweeps evenly to the next line`() {
        val line = LyricLine(0, "abcd")
        sungChars(line, 200, 95) shouldBeEqualTo 2 // 95% of the time until the next line
        sungChars(line, 200, 190) shouldBeEqualTo 4
    }

    @Test
    fun `fraction moves smoothly inside a character`() {
        val line = LyricLine(0, "abcd")
        sungFraction(line, 400, 47) shouldBeEqualTo 47 * 4 / 380f
        sungFraction(line, 400, 190) shouldBeEqualTo 2f
        sungFraction(line, 400, 380) shouldBeEqualTo 4f
        sungFraction(line, 400, 900) shouldBeEqualTo 4f
        sungFraction(line, 400, -5) shouldBeEqualTo 0f
        val words = LyricLine(1000, "Hello you", listOf(LyricWord(0, 1000), LyricWord(6, 2000)))
        sungFraction(words, 5000, 1250) shouldBeEqualTo 1.5f
        sungFraction(words, 5000, 500) shouldBeEqualTo 0f
    }

    @Test
    fun `estimate is capped over a long gap and on the last line`() {
        val line = LyricLine(0, "abcd") // 4 letters: done by 520 ms at most
        sungChars(line, 30_000, 260) shouldBeEqualTo 2
        sungChars(line, 30_000, 520) shouldBeEqualTo 4
        sungChars(line, null, 520) shouldBeEqualTo 4
    }
}
