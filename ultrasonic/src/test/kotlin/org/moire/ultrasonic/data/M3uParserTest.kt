/*
 * M3uParserTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test

class M3uParserTest {
    private val base = "/storage/EC95-4FBB/Music/Lists"

    @Test
    fun `relative and absolute entries are resolved`() {
        val text = """
            #EXTM3U
            #EXTINF:215,Some Band - One
            ../Album/01 One.mp3
            /storage/EC95-4FBB/Music/Other/02 Two.mp3
            Three.flac
        """.trimIndent()
        val entries = M3uParser.parse(text, base)
        entries.map { it.path } shouldBeEqualTo listOf(
            "/storage/EC95-4FBB/Music/Album/01 One.mp3",
            "/storage/EC95-4FBB/Music/Other/02 Two.mp3",
            "/storage/EC95-4FBB/Music/Lists/Three.flac"
        )
        entries[0].title shouldBeEqualTo "Some Band - One"
        entries[1].title shouldBeEqualTo null
    }

    @Test
    fun `windows separators, blank lines, comments and web streams`() {
        val text = "\uFEFF#EXTM3U\r\n\r\n# a comment\r\nsub\\a.mp3\r\n" +
            "http://example.test/radio\r\n./b.mp3\r\n"
        M3uParser.parse(text, "$base/").map { it.path } shouldBeEqualTo listOf(
            "$base/sub/a.mp3",
            "$base/b.mp3"
        )
    }

    @Test
    fun `file urls are decoded`() {
        M3uParser.parse("file:///storage/x/My%20Song.mp3", base)[0].path shouldBeEqualTo
            "/storage/x/My Song.mp3"
    }

    @Test
    fun `playlist ids are recognised`() {
        isLocalPlaylistId("local-m3u:%2Fx").shouldBeTrue()
        isLocalPlaylistId("42").shouldBeFalse()
        isLocalPlaylistId(null).shouldBeFalse()
    }
}
