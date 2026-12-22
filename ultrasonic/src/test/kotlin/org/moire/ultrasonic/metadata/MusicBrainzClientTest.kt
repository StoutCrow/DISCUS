package org.moire.ultrasonic.metadata

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class MusicBrainzClientTest {
    @Test
    fun `limiter spaces requests one second apart`() {
        var now = 0L
        val sleeps = mutableListOf<Long>()
        val limiter = RequestLimiter(1000, { now }, {
            sleeps += it
            now += it
        })

        limiter.acquire() // first goes straight through
        now += 300
        limiter.acquire() // waits the remaining 700
        now += 2000
        limiter.acquire() // already late: no wait

        assertEquals(listOf(700L), sleeps)
    }

    @Test
    fun `user agent has version and placeholder contact only`() {
        val ua = MusicBrainzClient("5.4.0").userAgent

        assertEquals("Discus/5.4.0 ( contact-placeholder )", ua)
    }

    @Test
    fun `live requests are refused while contact is the placeholder`() {
        val result = MusicBrainzClient("1").find(SongQuery("A", "T", musicBrainzTrackId = "id"))

        assertTrue(result.isFailure)
        assertTrue(result.exceptionOrNull() is IllegalStateException)
    }

    @Test
    fun `cover art requests are refused while contact is the placeholder`() {
        val client = MusicBrainzClient("1")
        val release = ReleaseInfo("rel", null, null, null, null, "rg", null)

        assertTrue(
            runCatching {
                client.coverArt(release)
            }.exceptionOrNull() is IllegalStateException
        )
        assertTrue(
            runCatching { client.imageBytes("https://example.org/a.jpg") }
                .exceptionOrNull() is IllegalStateException
        )
    }

    @Test
    fun `search url quotes and escapes terms`() {
        val url = MusicBrainzClient("1").searchUrl(SongQuery("AC/DC", "Say \"Hi\"", "Album"))!!

        assertEquals(
            "recording:\"Say \\\"Hi\\\"\" AND artist:\"AC/DC\" AND release:\"Album\"",
            url.queryParameter("query")
        )
        assertEquals("5", url.queryParameter("limit"))
        assertEquals("json", url.queryParameter("fmt"))
    }

    @Test
    fun `search url is null with nothing to search for`() {
        assertNull(MusicBrainzClient("1").searchUrl(SongQuery(" ", null)))
    }

    @Test
    fun `lookup url asks for relations`() {
        val url = MusicBrainzClient("1").lookupUrl("abc")

        assertEquals("/ws/2/recording/abc", url.encodedPath)
        assertTrue(url.queryParameter("inc")!!.contains("work-level-rels"))
    }
}
