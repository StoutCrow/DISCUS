/*
 * AirwavesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.air

import java.time.LocalDate
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class AirwavesTest {
    @get:Rule
    val folder = TemporaryFolder()

    @Test
    fun `stations that can be played, with what is known of them`() {
        val found = Airwaves.stationsIn(
            """[{"name":" Jazz ","url":"http://a/x","url_resolved":"http://a/live","codec":"MP3",
                "bitrate":128,"country":"France","favicon":""},
                {"name":"In pieces","url":"http://a/b.m3u8","hls":1},
                {"name":"A file","url":"file:///etc/passwd"},{"name":"","url":"http://a/c"}]"""
        )
        assertEquals(
            listOf(Station("Jazz", "http://a/live", null, "France \u00B7 MP3 \u00B7 128 kbps")),
            found
        )
    }

    private val feed = """<?xml version="1.0"?>
        <rss xmlns:itunes="http://www.itunes.com/dtds/podcast-1.0.dtd"><channel>
        <title>The &nbsp;Show</title><itunes:author>Someone</itunes:author>
        <image><url>http://a/small.jpg</url><title>Not this</title></image>
        <itunes:image href="http://a/large.jpg"/>
        <item><title>Old &amp; good</title><guid> one </guid>
          <enclosure url="http://a/1.mp3" type="audio/mpeg"/>
          <pubDate>Fri, 04 Dec 2026 23:30:00 EST</pubDate>
          <itunes:duration>1:02:03</itunes:duration></item>
        <item><title>Only words</title><description><![CDATA[<b>x</b>]]></description></item>
        <item><title>New</title><itunes:title>Not this</itunes:title>
          <enclosure url="http://a/2.mp3"/><pubDate>Mon, 7 Dec 2026 08:00 +0100</pubDate>
          <itunes:duration>90</itunes:duration></item></channel></rss>"""

    @Test
    fun `the episodes of a feed, newest first`() {
        val show = Airwaves.feedIn(feed.toByteArray(), "http://a/feed")
        assertTrue(show.title.startsWith("The"))
        assertEquals("Someone" to "http://a/large.jpg", show.author to show.art)
        assertEquals(
            listOf(
                Episode("http://a/2.mp3", "New", "http://a/2.mp3", LocalDate.of(2026, 12, 7), 90),
                Episode("one", "Old & good", "http://a/1.mp3", LocalDate.of(2026, 12, 4), 3723)
            ),
            show.episodes
        )
        assertThrows(NotOnAirException::class.java) {
            Airwaves.feedIn("<html><body>Hello</body></html>".toByteArray(), "http://a")
        }
    }

    @Test
    fun `lengths and lists`() {
        assertEquals(
            listOf(3723, 90, 0, 0),
            listOf("62:03", "90", "soon", null).map(Airwaves::seconds)
        )
        assertEquals("http://a/s", Airwaves.firstIn("[playlist]\nFile1=http://a/s\nTitle1=x"))
        assertEquals("http://a/s", Airwaves.firstIn("#EXTM3U\n#EXTINF:-1,x\nhttp://a/s"))
        assertNull(Airwaves.firstIn("nothing"))
    }

    @Test
    fun `what is saved is there again, with the place in an episode`() {
        val store = AirStore(folder.root)
        val station = Station("Jazz", "http://a/live")
        val show = Airwaves.feedIn(feed.toByteArray(), "http://a/feed")
        val (new, old) = show.episodes
        store.keep(station, true)
        store.subscribe(show)
        store.setSpeed(show.feed, 1.5f)
        assertEquals(1.5f, store.subscribe(show).speed)
        store.remember(show.feed, old, 600, 3723)
        store.remember(show.feed, new, 3, 90)
        val again = AirStore(folder.root).state.value
        assertEquals(store.state.value, again)
        assertTrue(again.isSaved(station))
        assertEquals(EpisodePlace(600, false), again.place(show.feed, old))
        assertNull(again.place(show.feed, new))
        // Near its end it counts as heard, and starts over.
        store.remember(show.feed, old, 3700, 3723)
        assertEquals(EpisodePlace(0, true), store.state.value.place(show.feed, old))
        store.keep(station, false)
        store.unsubscribe(show.feed)
        assertFalse(AirStore(folder.root).state.value.isSaved(station))
        assertNull(AirStore(folder.root).state.value.show(show.feed))
    }
}
