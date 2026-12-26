/*
 * PcRemoteTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import javax.crypto.KeyGenerator
import javax.net.SocketFactory
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.emptyFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.tls.HandshakeCertificates
import okhttp3.tls.HeldCertificate
import org.json.JSONArray
import org.json.JSONObject
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.PasswordCipher
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** The rules of Disctop's docs/remote.md, against a stand-in PC over real TLS. */
@RunWith(RobolectricTestRunner::class)
@Config(application = android.app.Application::class)
class PcRemoteTest {
    private val certificate = HeldCertificate.Builder().ecdsa256().build()
    private val server = MockWebServer()
    private val heard = LinkedBlockingQueue<JSONObject>()
    private lateinit var phone: WebSocket
    private var welcome = """{"type":"welcome","v":1,"name":"PC","remote":1}"""
    private var clock = 1_000L
    private var stored = ""
    private val key = KeyGenerator.getInstance("AES").apply { init(256) }.generateKey()
    private val devices = PairedDevices(PasswordCipher { key }, { stored }, { stored = it })
    private val link = DeviceLink(
        devices,
        DeviceLink.Me({ "phone" }, { "Phone" }),
        DeviceLink.Home({ SocketFactory.getDefault() }, { emptyFlow() }),
        object : HandoffTaker {
            override suspend fun take(handoff: LinkMessage.Handoff, from: String) = null
            override fun cancel(id: String) = Unit
        }
    )
    private val remote = PcRemote(link, "pc") { clock }
    private val refused = mutableListOf<PcRemote.Refusal>()

    private val listener = object : WebSocketListener() {
        override fun onOpen(webSocket: WebSocket, response: Response) {
            phone = webSocket
        }

        override fun onMessage(webSocket: WebSocket, text: String) {
            val json = JSONObject(text)
            if (json.getString("type") == "hello") webSocket.send(welcome) else heard += json
        }

        override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
            webSocket.close(code, null)
        }
    }

    @After
    fun tearDown() {
        link.cancel()
        server.close()
    }

    /** Runs [block] with the remote's screen open. */
    private fun open(block: suspend () -> Unit) = runBlocking {
        val tls = HandshakeCertificates.Builder().heldCertificate(certificate).build()
        server.useHttps(tls.sslSocketFactory(), false)
        repeat(2) { server.enqueue(MockResponse().withWebSocketUpgrade(listener)) }
        server.start()
        val print = Fingerprint.of(certificate.certificate)
        devices.add(PairedDevice("pc", "PC", print, "token", server.hostName, server.port))
        remote.onRefused = { refused += it }
        link.start()
        val screen: Job = launch { remote.follow() }
        block()
        screen.cancel()
    }

    private suspend fun next(type: String): JSONObject = withContext(Dispatchers.IO) {
        heard.poll(5, TimeUnit.SECONDS)
    }!!.also { assertEquals(type, it.getString("type")) }

    private fun state(open: String, seq: Int, change: JSONObject.() -> Unit = {}) {
        val json = JSONObject(
            """{"type":"remote-state","v":1,"kind":"song","song":{"title":"One","artist":"A"},
            "playing":true,"opening":false,"positionMs":61000,"durationMs":200000,"speed":1,
            "volume":65,"shuffle":false,"repeat":"off","index":1,"queue":"q1","total":3}"""
        )
        phone.send(json.put("id", open).put("seq", seq).apply(change).toString())
    }

    private fun answer(ask: JSONObject, ok: Boolean, reason: String? = null) = phone.send(
        JSONObject().put("type", "remote-done").put("id", ask.getString("id")).put("ok", ok)
            .putOpt("reason", reason).toString()
    )

    private suspend fun until(what: (PcRemote.View) -> Boolean) =
        withTimeout(5_000) { remote.view.first(what) }

    @Test
    fun `shows the newest state and says goodbye`() {
        var open = ""
        open {
            open = next("remote-open").getString("id")
            state("another", 9) { put("volume", 1) }
            state(open, 5)
            val view = until { it.state != null }
            assertEquals(65, view.state?.volume)
            assertEquals(63_000L, view.state?.positionAfter(clock + 2_000 - view.saidAt))
            state(open, 4) { put("volume", 2) }
            state(open, 6) { put("volume", 3).put("playing", false) }
            assertEquals(3, until { it.state?.volume != 65 }.state?.volume)
            assertEquals(61_000L, remote.view.value.state?.positionAfter(9_000))
        }
        val bye = heard.poll(5, TimeUnit.SECONDS)!!
        assertEquals("remote-close" to open, bye.getString("type") to bye.getString("id"))
    }

    @Test
    fun `what was set stays shown until a state has it`() = open {
        val open = next("remote-open").getString("id")
        state(open, 1)
        until { it.state != null }
        remote.volume(20)
        val ask = next("remote-do")
        assertEquals("volume" to 20, ask.getString("action") to ask.getInt("level"))
        assertEquals(20, remote.view.value.state?.volume)
        // This one was on its way before the PC heard of it.
        state(open, 2) { put("index", 2) }
        assertEquals(20, until { it.state?.index == 2 }.state?.volume)
        answer(ask, true)
        state(open, 3) { put("volume", 21) }
        until { it.state?.volume == 21 }

        clock += 4_000
        remote.play(false)
        val pause = next("remote-do")
        assertEquals("pause", pause.getString("action"))
        assertFalse(remote.view.value.state!!.playing)
        answer(pause, false, "nothing")
        until { it.state?.playing == true }
        assertEquals(listOf(PcRemote.Refusal.NOTHING), refused)
    }

    @Test
    fun `the queue comes in pages and is asked for again after a change`() = open {
        val open = next("remote-open").getString("id")
        state(open, 1)
        until { it.state != null }
        fun page(ask: JSONObject, queue: String, vararg titles: String) = phone.send(
            JSONObject().put("type", "remote-queue").put("id", ask.getString("id"))
                .put("queue", queue).put("total", 3).put("from", ask.getInt("from"))
                .put("songs", JSONArray(titles.map { JSONObject().put("title", it) })).toString()
        )
        remote.need(2)
        remote.need(1)
        val first = next("remote-list")
        assertEquals(0, first.getInt("from"))
        page(first, "q1", "a", "b") // fewer than asked
        val rest = next("remote-list")
        assertEquals(2, rest.getInt("from"))
        page(rest, "q1", "c")
        val songs = until { it.songs.size == 3 }.songs
        assertEquals(listOf("a", "b", "c"), (0..2).map { songs[it]?.title })
        remote.need(2)
        remote.move(2, 0)
        val move = next("remote-do")
        assertEquals("q1", move.getString("queue"))
        assertEquals(2 to 0, move.getInt("index") to move.getInt("to"))
        state(open, 2) { put("queue", "q2") }
        until { it.songs.isEmpty() }
        remote.need(0)
        page(next("remote-list"), "q1", "old")
        state(open, 3) { put("queue", "q2").put("volume", 1) }
        assertTrue(until { it.state?.volume == 1 }.songs.isEmpty())
    }

    @Test
    fun `the cover of now is shown and one that is gone is not asked for again`() = open {
        val open = next("remote-open").getString("id")
        fun picture(ask: JSONObject, data: String?) = phone.send(
            JSONObject().put("type", "remote-picture").put("id", ask.getString("id"))
                .put("cover", ask.getString("cover")).putOpt("data", data).toString()
        )
        state(open, 1) { put("cover", "c1") }
        picture(next("remote-cover"), "AQI=")
        assertEquals(listOf<Byte>(1, 2), until { it.cover != null }.cover?.second?.toList())
        state(open, 2) { put("cover", "c2") }
        assertNull(until { it.cover == null }.cover)
        picture(next("remote-cover"), null)
        state(open, 3) { put("cover", "c2") }
        state(open, 4) { put("cover", "c2").put("volume", 9) }
        until { it.state?.volume == 9 }
        remote.skip(forward = true)
        assertEquals("next", next("remote-do").getString("action"))
    }

    @Test
    fun `says when the PC does not allow it or is too old`() {
        open {
            next("remote-open")
            phone.send("""{"type":"remote-off","v":1,"id":"x"}""")
            until { it.contact == PcRemote.Contact.NOT_ALLOWED }
            remote.ask()
            state(next("remote-open").getString("id"), 1)
            until { it.contact == PcRemote.Contact.OPEN }
            welcome = """{"type":"welcome","v":1,"name":"PC"}"""
            phone.close(1000, null)
            until { it.contact == PcRemote.Contact.TOO_OLD }
        }
    }
}
