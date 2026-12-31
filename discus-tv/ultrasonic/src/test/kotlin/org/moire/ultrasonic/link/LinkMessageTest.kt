/*
 * LinkMessageTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import java.net.InetAddress
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(application = android.app.Application::class)
class LinkMessageTest {
    private val song = HandoffSong("t1", "mb", "Hey Ya!", "Outkast", "The Love Below", 235)
    private val handoff = LinkMessage.Handoff(
        "h1",
        listOf(song, song.copy(trackId = null, mbid = null, durationSec = null)),
        1,
        61_500,
        true,
        LinkMessage.Repeat.ALL
    )

    @Test
    fun `every message reads as it was written`() {
        listOf(
            LinkMessage.Pair("d", "Phone", "s"),
            LinkMessage.Paired("t"),
            LinkMessage.PairRefused("declined"),
            LinkMessage.Hello("d", "t"),
            LinkMessage.Hello("d", "t", rooms = true, remote = true),
            LinkMessage.Welcome("PC"),
            LinkMessage.Welcome("PC", remote = true),
            LinkMessage.RoomDo("r1", "seek", 12_000),
            handoff,
            LinkMessage.Result("h1", true, 2),
            LinkMessage.Result("h1", false, reason = "busy"),
            LinkMessage.Cancel("h1"),
            LinkMessage.RemoteOpen("open-1"),
            LinkMessage.RemoteClose("open-1"),
            LinkMessage.RemoteOff("open-1"),
            LinkMessage.RemoteState(
                id = "open-1",
                seq = 3,
                kind = "song",
                song = song,
                playing = true,
                opening = false,
                problem = true,
                positionMs = 15_000,
                durationMs = 235_000,
                speed = 1.0,
                volume = 72,
                shuffle = true,
                repeat = LinkMessage.Repeat.ALL,
                index = 0,
                queue = "q1",
                total = 2,
                cover = "c1"
            ),
            LinkMessage.RemoteList("list-1", 10, 50),
            LinkMessage.RemoteQueue("list-1", "q1", 2, 0, listOf(song)),
            LinkMessage.RemoteCover("cov-1", "c1"),
            LinkMessage.RemotePicture("cov-1", "c1", "image/png", "AAAA"),
            LinkMessage.RemoteDo("do-1", "volume", level = 65),
            LinkMessage.RemoteDo("do-2", "seek", positionMs = 45_000),
            LinkMessage.RemoteDo("do-3", "jump", queue = "q1", index = 1),
            LinkMessage.RemoteDo("do-4", "move", queue = "q1", index = 0, to = 1),
            LinkMessage.RemoteDone("do-1", true),
            LinkMessage.RemoteDone("do-3", false, LinkMessage.QUEUE_CHANGED)
        ).forEach { assertEquals(it, LinkMessage.decode(LinkMessage.encode(it))) }
    }

    @Test
    fun `the PC's own words are read`() {
        val text = """{"type":"handoff","v":1,"id":"x","index":0,"positionMs":5,"playing":false,
            "repeat":"one","new":1,"songs":[{"title":"A","artist":null,"durationSec":0}]}"""
        val read = LinkMessage.decode(text) as LinkMessage.Handoff
        assertEquals(LinkMessage.Repeat.ONE, read.repeat)
        assertEquals(HandoffSong(null, null, "A", null, null, null), read.songs.single())

        val remoteDo = """{"type":"remote-do","v":1,"id":"r1","action":"volume","level":40}"""
        assertEquals(
            LinkMessage.RemoteDo("r1", "volume", level = 40),
            LinkMessage.decode(remoteDo)
        )
    }

    @Test
    fun `nonsense is left alone`() {
        listOf(
            "",
            "[]",
            "{}",
            """{"type":"dance"}""",
            """{"type":"welcome"""",
            """{"type":"handoff","id":"x","index":1,"songs":[{"title":"A"}]}""",
            """{"type":"handoff","id":"x","index":0,"songs":[]}"""
        ).forEach { assertNull(it, LinkMessage.decode(it)) }
    }

    @Test
    fun `a pairing link stays in the home network`() {
        val fp = "A".repeat(42) + "A"
        val secret = "B".repeat(22)
        fun link(host: String, port: Int = 5000, print: String = fp, key: String = secret) =
            "discus://pair?v=1&id=pc&name=My%20PC&host=$host&port=$port&fp=$print&secret=$key"

        val good = PairLink.parse(link("192.168.1.20"))
        assertEquals("My PC", good?.name)
        assertFalse("$good".contains(secret))
        listOf("10.0.0.2", "172.20.1.1", "fe80::1", "fd12:3456::1").forEach {
            assertNotNull(it, PairLink.parse(link(it)))
        }
        // Of a shared Wi-Fi: may be read, and is checked again when connecting (isNear).
        assertNotNull(PairLink.parse(link("100.64.0.1")))
        listOf("8.8.8.8", "100.128.0.1", "example.com", "127.0.0.1", "2001:db8::1", "").forEach {
            assertNull(it, PairLink.parse(link(it)))
        }
        assertNull(PairLink.parse(link("10.0.0.2", port = 0)))
        assertNull(PairLink.parse(link("10.0.0.2", print = "AAAA")))
        assertNull(PairLink.parse(link("10.0.0.2", key = "AAAA")))
        assertNull(PairLink.parse(link("10.0.0.2").replace("v=1", "v=2")))
        assertNull(PairLink.parse("https://pair?v=1"))
        assertNull(PairLink.parse("hello"))
    }

    @Test
    fun `a long queue is sent from the current song on`() {
        val queue = (0 until 1500).toList()
        assertEquals(700 to 0, HandoffRules.part(queue, 700).let { it.first.first() to it.second })
        assertEquals(800, HandoffRules.part(queue, 700).first.size)
        assertEquals(1000, HandoffRules.part(queue, 100).first.size)
        assertEquals(listOf(1, 2) to 1, HandoffRules.part(listOf(1, 2), 1))
    }

    @Test
    fun `the place stays inside the song`() {
        assertEquals(9_000, HandoffRules.position(12_000, 10))
        assertEquals(5_000, HandoffRules.position(5_000, 10))
        assertEquals(12_000, HandoffRules.position(12_000, null))
        assertTrue(HandoffRules.position(12_000, 1) == 0L)
    }

    @Test
    fun `an address of a shared Wi-Fi is used only in the phone's own subnet`() {
        fun near(host: String, own: String, prefix: Int = 19) =
            HomeAddress.isNear(host, listOf(InetAddress.getByName(own) to prefix))
        assertTrue(near("100.70.1.2", "100.70.31.9"))
        assertFalse("another subnet", near("100.70.32.2", "100.70.31.9"))
        assertFalse("a phone at home", near("100.70.1.2", "192.168.1.5", 24))
        assertFalse("Tailscale gives single addresses", near("100.70.1.2", "100.70.1.3", 32))
        assertFalse("just outside", near("100.128.0.1", "100.128.0.2"))
        assertFalse("public", near("8.8.8.8", "8.8.8.9"))
        assertTrue("private ones as before", near("192.168.1.2", "10.0.0.1"))
        assertFalse(near("example.org", "100.70.31.9"))
    }
}
