/*
 * DeviceLinkTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import javax.crypto.KeyGenerator
import javax.net.SocketFactory
import kotlinx.coroutines.async
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.emptyFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.tls.HandshakeCertificates
import okhttp3.tls.HeldCertificate
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.PasswordCipher
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** Against a stand-in for Discus Desktop, over real TLS. */
@RunWith(RobolectricTestRunner::class)
@Config(application = android.app.Application::class)
class DeviceLinkTest {
    private class Pc : WebSocketListener() {
        // An old, nameless certificate: only its fingerprint may matter.
        val certificate: HeldCertificate = HeldCertificate.Builder().ecdsa256()
            .validityInterval(0, 1_000).build()
        val heard = LinkedBlockingQueue<LinkMessage>()
        val server = MockWebServer()
        lateinit var phone: WebSocket
        var answer: (LinkMessage) -> LinkMessage? = { null }

        init {
            val tls = HandshakeCertificates.Builder().heldCertificate(certificate).build()
            server.useHttps(tls.sslSocketFactory(), false)
            repeat(3) { server.enqueue(MockResponse().withWebSocketUpgrade(this)) }
            server.start()
        }

        override fun onOpen(webSocket: WebSocket, response: Response) {
            phone = webSocket
        }

        override fun onMessage(webSocket: WebSocket, text: String) {
            val message = LinkMessage.decode(text) ?: return
            heard += message
            answer(message)?.let { webSocket.send(LinkMessage.encode(it)) }
        }

        override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
            webSocket.close(code, null)
        }

        fun next(): LinkMessage? = heard.poll(5, TimeUnit.SECONDS)
    }

    private val pc = Pc()
    private var stored = ""
    private val key = KeyGenerator.getInstance("AES").apply { init(256) }.generateKey()
    private val devices = devices()
    private val taken = LinkedBlockingQueue<LinkMessage>()
    private val link = DeviceLink(
        devices,
        DeviceLink.Me({ "phone-id" }, { "Phone" }),
        DeviceLink.Home({ SocketFactory.getDefault() }, { emptyFlow() }),
        object : HandoffTaker {
            override suspend fun take(
                handoff: LinkMessage.Handoff,
                from: String
            ): LinkMessage.Result {
                taken += handoff
                return LinkMessage.Result(handoff.id, true)
            }

            override fun cancel(id: String) {
                taken += LinkMessage.Cancel(id)
            }
        }
    )
    private val handoff = LinkMessage.Handoff(
        "h",
        listOf(HandoffSong("t", null, "A", null, null, 10)),
        0,
        0,
        true,
        LinkMessage.Repeat.OFF
    )

    private fun devices() = PairedDevices(PasswordCipher { key }, { stored }, { stored = it })

    private fun pairLink(print: String = Fingerprint.of(pc.certificate.certificate)) =
        PairLink("pc-id", "My PC", pc.server.hostName, pc.server.port, print, "secret")

    @Before
    fun setUp() {
        pc.answer = {
            when (it) {
                is LinkMessage.Pair -> LinkMessage.Paired("token")
                is LinkMessage.Hello -> LinkMessage.Welcome("My PC")
                else -> null
            }
        }
    }

    @After
    fun tearDown() {
        link.cancel()
        pc.server.close()
    }

    @Test
    fun `pairs, then a song goes both ways`() = runBlocking {
        assertEquals(DeviceLink.PairResult.PAIRED, link.pair(pairLink()))
        assertEquals(LinkMessage.Pair("phone-id", "Phone", "secret"), pc.next())
        // The PC refuses whoever sends one: only web pages do.
        assertNull(pc.server.takeRequest().headers["Origin"])
        assertFalse("the token is not stored as it is", "\"token\":\"token\"" in stored)
        assertEquals("token", devices().all.value.single().token)

        link.start()
        withTimeout(5_000) { link.linked.first { it.isNotEmpty() } }
        assertEquals(LinkMessage.Hello("phone-id", "token"), pc.next())

        val answer = link.send("pc-id", handoff)!!
        assertEquals(handoff, pc.next())
        pc.phone.send(LinkMessage.encode(LinkMessage.Result("h", true, 1)))
        assertEquals(1, withTimeout(5_000) { answer.await() }.skipped)

        pc.phone.send(LinkMessage.encode(handoff.copy(id = "back")))
        assertEquals("back", (taken.poll(5, TimeUnit.SECONDS) as LinkMessage.Handoff).id)
        assertEquals(LinkMessage.Result("back", true), pc.next())
        pc.phone.send(LinkMessage.encode(LinkMessage.Cancel("back")))
        assertEquals(LinkMessage.Cancel("back"), taken.poll(5, TimeUnit.SECONDS))

        // The PC goes away and comes back.
        pc.phone.close(1000, null)
        withTimeout(5_000) { link.linked.first { it.isEmpty() } }
        withTimeout(5_000) { link.linked.first { it.isNotEmpty() } }

        devices.remove("pc-id")
        withTimeout(5_000) { link.linked.first { it.isEmpty() } }
        assertNull(link.send("pc-id", handoff))
    }

    @Test
    fun `another certificate gets nothing`() = runBlocking {
        val other = HeldCertificate.Builder().ecdsa256().build().certificate
        val result = link.pair(pairLink(Fingerprint.of(other)))
        assertEquals(DeviceLink.PairResult.UNREACHABLE, result)
        assertTrue(pc.heard.isEmpty())
        assertTrue(devices.all.value.isEmpty())
    }

    @Test
    fun `a no on the PC is told`() = runBlocking {
        pc.answer = { LinkMessage.PairRefused("declined") }
        assertEquals(DeviceLink.PairResult.DECLINED, link.pair(pairLink()))
        assertTrue(devices.all.value.isEmpty())
    }

    @Test
    fun `unpaired on the PC, it is forgotten here`() = runBlocking {
        link.pair(pairLink())
        pc.answer = {
            pc.phone.close(LinkSession.UNPAIRED, null)
            null
        }
        link.start()
        withTimeout(5_000) { devices.all.first { it.isEmpty() } }
        assertTrue(link.linked.value.isEmpty())
    }

    @Test
    fun `without a welcome it is not connected`() = runBlocking {
        pc.answer = { if (it is LinkMessage.Hello) handoff else LinkMessage.Paired("token") }
        link.pair(pairLink())
        link.start()
        val connected = async { withTimeoutOrNull(1_500) { link.linked.first { it.isNotEmpty() } } }
        assertNull(connected.await())
        assertTrue(taken.isEmpty())
    }

    @Test
    fun `remote guest announces capability and receives remote messages`() = runBlocking {
        link.pair(pairLink())
        assertEquals(LinkMessage.Pair("phone-id", "Phone", "secret"), pc.next())
        val remoteHeard = LinkedBlockingQueue<LinkMessage>()
        val remoteSend = LinkedBlockingQueue<(LinkMessage) -> Boolean>()
        link.remote = object : RemoteGuest {
            override fun joined(pc: String, send: (LinkMessage) -> Boolean) {
                remoteSend += send
            }

            override fun left(pc: String) = Unit

            override fun hear(pc: String, message: LinkMessage) {
                remoteHeard += message
            }
        }
        link.start()
        withTimeout(5_000) { link.linked.first { it.isNotEmpty() } }
        assertEquals(
            LinkMessage.Hello("phone-id", "token", rooms = false, remote = true),
            pc.next()
        )

        val cmd = LinkMessage.RemoteDo("r1", "volume", level = 55)
        pc.phone.send(LinkMessage.encode(cmd))
        assertEquals(cmd, remoteHeard.poll(5, TimeUnit.SECONDS))

        val send = remoteSend.poll(5, TimeUnit.SECONDS)!!
        assertTrue(send(LinkMessage.RemoteDone("r1", true)))
        assertEquals(LinkMessage.RemoteDone("r1", true), pc.next())
    }
}
