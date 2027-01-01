/*
 * OnlineLyricsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.lyrics

import java.io.IOException
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.json.JSONObject
import org.junit.Assert.assertThrows
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class OnlineLyricsTest {
    @get:Rule
    val folder = TemporaryFolder()

    private val sent = mutableListOf<Request>()
    private var code = 200
    private var body = "{}"
    private var retryAfter: String? = null
    private var time = 1_000_000_000_000L

    private val client = OkHttpClient.Builder().addInterceptor { chain ->
        sent += chain.request()
        Response.Builder().request(chain.request()).protocol(Protocol.HTTP_1_1).code(code)
            .message("test").body(body.toResponseBody())
            .apply { retryAfter?.let { header("Retry-After", it) } }.build()
    }.build()
    private val online by lazy {
        OnlineLyrics(folder.root, LrcLib(client, "Test/1") { time }) { time }
    }
    private val song =
        Track(id = "7", title = "Still Alive", artist = "GLaDOS", album = "Portal", duration = 176)

    private val yaml = """
        version: "1.0"
        lines:
          - text: This was
            words:
              - text: "This "
                start_ms: 290
              - text: was
                start_ms: 536
            start_ms: 290
            end_ms: 3840
          - text: "HUGE: yes"
            words:
              - text: "HUGE: "
                start_ms: 3840
              - text: "yes"
                start_ms: 6629
            start_ms: 3840
            end_ms: 9010
          - text: No words here
            start_ms: 61050
        plain: |
          This was
    """.trimIndent()

    private fun answer(vararg fields: Pair<String, Any?>) {
        body =
            JSONObject().apply {
                fields.forEach { (k, v) -> put(k, v ?: JSONObject.NULL) }
            }.toString()
    }

    @Test
    fun `word times come first and only a true end is kept`() {
        answer("hasWordSync" to true, "lyricsfile" to yaml, "syncedLyrics" to "[00:01.00]line")
        val lines = online.search(song)!!.lines
        lines.map { it.text } shouldBeEqualTo listOf("This was", "HUGE: yes", "No words here")
        lines[0].words shouldBeEqualTo listOf(LyricWord(0, 290), LyricWord(5, 536))
        lines[1].words shouldBeEqualTo listOf(LyricWord(0, 3840), LyricWord(6, 6629, 9010))
        lines[2].timeMs shouldBeEqualTo 61_050L
        online.saved(song)!!.detail shouldBeEqualTo MOST_DETAIL
    }

    @Test
    fun `an unreadable word file still gives the line times`() {
        answer("hasWordSync" to true, "lyricsfile" to "a: [", "syncedLyrics" to "[00:01.00]line")
        online.search(song)!!.detail shouldBeEqualTo 2
    }

    @Test
    fun `only the song's name and length are sent`() {
        answer("plainLyrics" to "text", "syncedLyrics" to null)
        online.search(song)!!.detail shouldBeEqualTo 1
        val url = sent.single().url
        url.host shouldBeEqualTo "lrclib.net"
        url.queryParameterNames shouldBeEqualTo
            setOf("track_name", "artist_name", "album_name", "duration")
        url.queryParameter("duration") shouldBeEqualTo "176"
    }

    @Test
    fun `a song without lyrics is not asked about again for two weeks`() {
        time = System.currentTimeMillis()
        code = 404
        online.worthSearching(song).shouldBeTrue()
        online.search(song).shouldBeNull()
        online.worthSearching(song).shouldBeFalse()
        time += 15L * 24 * 60 * 60 * 1000
        online.worthSearching(song).shouldBeTrue()
    }

    @Test
    fun `a pause the site asks for is kept and nothing is saved`() {
        code = 429
        retryAfter = "30"
        assertThrows(IOException::class.java) { online.search(song) }
        assertThrows(IOException::class.java) { online.search(song) }
        sent.size shouldBeEqualTo 1
        online.worthSearching(song).shouldBeTrue()
        time += 31_000
        code = 200
        answer("syncedLyrics" to "[00:01.00]line")
        online.search(song)!!.synced.shouldBeTrue()
    }
}
