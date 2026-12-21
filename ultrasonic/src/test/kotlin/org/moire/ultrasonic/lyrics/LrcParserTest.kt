/*
 * LrcParserTest.kt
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

class LrcParserTest {
    @Test
    fun `reads minutes seconds and fractions of every length`() {
        val doc = LrcParser.parse("[00:01]a\n[00:02.5]b\n[01:03.25]c\n[00:04.125]d")
        doc.synced.shouldBeTrue()
        doc.lines.map { it.timeMs } shouldBeEqualTo listOf(1000L, 2500L, 4125L, 63250L)
        doc.lines.map { it.text } shouldBeEqualTo listOf("a", "b", "d", "c")
    }

    @Test
    fun `one line with several stamps appears several times, sorted`() {
        val doc = LrcParser.parse("[00:10.00][00:30.00]chorus\n[00:20.00]verse")
        doc.lines.map { it.timeMs to it.text } shouldBeEqualTo
            listOf(10000L to "chorus", 20000L to "verse", 30000L to "chorus")
    }

    @Test
    fun `positive offset makes lines appear sooner and negative later`() {
        LrcParser.parse("[offset:+500]\n[00:02.00]x").lines[0].timeMs shouldBeEqualTo 1500L
        LrcParser.parse("[offset:-500]\n[00:02.00]x").lines[0].timeMs shouldBeEqualTo 2500L
        LrcParser.parse("[offset:5000]\n[00:02.00]x").lines[0].timeMs shouldBeEqualTo 0L
    }

    @Test
    fun `info tags are ignored and word stamps are stripped`() {
        val doc = LrcParser.parse("[ar:Someone]\n[ti:Song]\n[00:01.00]<00:01.00>Hel<00:01.40>lo")
        doc.lines.size shouldBeEqualTo 1
        doc.lines[0].text shouldBeEqualTo "Hello"
    }

    @Test
    fun `text without stamps is plain unsynced lyrics`() {
        val doc = LrcParser.parse("one\r\ntwo\r\n\r\nthree")
        doc.synced.shouldBeFalse()
        doc.lines.map { it.text } shouldBeEqualTo listOf("one", "two", "", "three")
    }

    @Test
    fun `empty input is empty`() {
        LrcParser.parse("").isEmpty.shouldBeTrue()
        LrcParser.parse("[ar:x]\n").isEmpty.shouldBeTrue()
    }

    @Test
    fun `line lookup follows the position`() {
        val doc = LrcParser.parse("[00:01.00]a\n[00:05.00]b\n[00:09.00]c")
        doc.lineIndexAt(0) shouldBeEqualTo -1
        doc.lineIndexAt(999) shouldBeEqualTo -1
        doc.lineIndexAt(1000) shouldBeEqualTo 0
        doc.lineIndexAt(4999) shouldBeEqualTo 0
        doc.lineIndexAt(5000) shouldBeEqualTo 1
        doc.lineIndexAt(999_999) shouldBeEqualTo 2
    }

    @Test
    fun `unsynced lyrics never have a current line`() {
        LyricsDoc.plain("a\nb").lineIndexAt(10_000) shouldBeEqualTo -1
    }

    @Test
    fun `uslt frame in utf8 and latin1`() {
        val utf8 =
            byteArrayOf(3) + "eng".toByteArray() + byteArrayOf(0) + "héllo\nworld".toByteArray()
        EmbeddedLyrics.fromUslt(utf8)!!.lines.map { it.text } shouldBeEqualTo
            listOf("héllo", "world")
        val latin = byteArrayOf(0) + "eng".toByteArray() + "d".toByteArray() + byteArrayOf(0) +
            "caf".toByteArray() + byteArrayOf(0xE9.toByte())
        EmbeddedLyrics.fromUslt(latin)!!.lines[0].text shouldBeEqualTo "café"
    }

    @Test
    fun `uslt frame in utf16 with bom`() {
        val text = "Hi\nyou".toByteArray(Charsets.UTF_16LE)
        val data = byteArrayOf(1) + "eng".toByteArray() + byteArrayOf(0, 0) +
            byteArrayOf(0xFF.toByte(), 0xFE.toByte()) + text
        EmbeddedLyrics.fromUslt(data)!!.lines.map { it.text } shouldBeEqualTo listOf("Hi", "you")
    }

    @Test
    fun `sylt frame in milliseconds`() {
        fun entry(text: String, ms: Int) = text.toByteArray() + byteArrayOf(0) +
            byteArrayOf(
                (ms shr 24).toByte(),
                (ms shr 16).toByte(),
                (ms shr 8).toByte(),
                ms.toByte()
            )
        val data = byteArrayOf(3) + "eng".toByteArray() + byteArrayOf(2, 1) + byteArrayOf(0) +
            entry("second", 5000) + entry("first", 1500)
        val doc = EmbeddedLyrics.fromSylt(data)!!
        doc.synced.shouldBeTrue()
        doc.lines.map { it.timeMs to it.text } shouldBeEqualTo
            listOf(1500L to "first", 5000L to "second")
    }

    @Test
    fun `sylt in mpeg frames and broken data are ignored`() {
        val frames = byteArrayOf(3) + "eng".toByteArray() + byteArrayOf(1, 1) + byteArrayOf(0)
        EmbeddedLyrics.fromSylt(frames).shouldBeNull()
        EmbeddedLyrics.fromUslt(byteArrayOf(3, 1)).shouldBeNull()
    }
}
