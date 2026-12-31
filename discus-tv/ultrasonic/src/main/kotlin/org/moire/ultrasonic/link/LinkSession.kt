/*
 * LinkSession.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import java.net.Proxy
import java.util.concurrent.TimeUnit
import javax.net.SocketFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.channels.ReceiveChannel
import okhttp3.ConnectionSpec
import okhttp3.HttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener

/** An open or opening connection to a PC. [incoming] ends when the connection does. */
class LinkSession private constructor() : WebSocketListener() {
    private val messages = Channel<LinkMessage>(Channel.BUFFERED)
    val incoming: ReceiveChannel<LinkMessage> = messages
    private lateinit var socket: WebSocket

    /** The PC doesn't know this phone any more: it was unpaired there. */
    @Volatile
    var unpaired = false
        private set

    /** Waits for the connection by itself; false when it is gone. */
    fun send(message: LinkMessage): Boolean = socket.send(LinkMessage.encode(message))

    fun close() {
        // Politely, and for good: an unanswered goodbye would keep the socket for a minute.
        if (!socket.close(NORMAL, null)) socket.cancel()
        messages.close()
    }

    override fun onMessage(webSocket: WebSocket, text: String) {
        if (text.length > LinkMessage.MAX_LENGTH) return webSocket.cancel()
        // A PC that sends more than can be read is not one of ours.
        val message = LinkMessage.decode(text) ?: return
        if (messages.trySend(message).isFailure) webSocket.cancel()
    }

    override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
        unpaired = code == UNPAIRED
        webSocket.close(NORMAL, null)
        messages.close()
    }

    override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
        messages.close()
    }

    companion object {
        private const val NORMAL = 1000

        /** How the PC closes a connection whose token it doesn't know. */
        const val UNPAIRED = 4001
        private const val CONNECT_S = 5L
        private const val PING_S = 20L

        /** [network] is the home network: the phone's VPN or mobile data must not carry this. */
        fun open(
            host: String,
            port: Int,
            fingerprint: String,
            network: SocketFactory?
        ): LinkSession = open(host, port, PinnedTrust(fingerprint), network)

        fun open(
            host: String,
            port: Int,
            trust: X509TrustManager,
            network: SocketFactory?
        ): LinkSession {
            val url = HttpUrl.Builder().scheme("https").host(host).port(port).build()
            val session = LinkSession()
            session.socket = client(trust, network)
                .newWebSocket(Request.Builder().url(url).build(), session)
            return session
        }

        // Never the client of the music server: this one trusts a certificate that one must not.
        private fun client(trust: X509TrustManager, network: SocketFactory?): OkHttpClient {
            val tls = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), null) }
            return OkHttpClient.Builder()
                .sslSocketFactory(tls.socketFactory, trust)
                // The fingerprint says who it is; the certificate's name says nothing.
                .hostnameVerifier { _, _ -> true }
                .connectionSpecs(listOf(ConnectionSpec.MODERN_TLS))
                .proxy(Proxy.NO_PROXY)
                .followRedirects(false)
                .connectTimeout(CONNECT_S, TimeUnit.SECONDS)
                .pingInterval(PING_S, TimeUnit.SECONDS)
                .apply { network?.let(::socketFactory) }
                .build()
        }
    }
}
