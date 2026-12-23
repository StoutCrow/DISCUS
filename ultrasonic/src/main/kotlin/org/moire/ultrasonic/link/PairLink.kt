/*
 * PairLink.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import android.net.Uri
import android.util.Base64
import java.net.Inet6Address
import java.net.InetAddress

/**
 * What the code on the PC's screen says: where the PC is, which certificate it has and a secret
 * that works once. Any web page can hold such a link, so the user is asked before it is used.
 */
data class PairLink(
    val id: String,
    val name: String,
    val host: String,
    val port: Int,
    /** SHA-256 of the PC's certificate. */
    val fingerprint: String,
    val secret: String
) {
    // Secrets stay out of the log.
    override fun toString() = "PairLink($name)"

    companion object {
        private const val SCHEME = "discus"
        private const val ACTION = "pair"
        private const val SECRET_BYTES = 16
        private const val MAX_NAME = 60
        private const val MAX_PORT = 65_535

        fun isPairLink(uri: Uri?) = uri?.scheme == SCHEME && uri.host == ACTION

        /** Null when it is not a link this version can use, or leads out of the home network. */
        fun parse(text: String): PairLink? {
            val uri = Uri.parse(text.trim())
            if (!isPairLink(uri)) return null
            fun value(key: String) = uri.getQueryParameter(key).orEmpty()
            val link = PairLink(
                value("id"),
                value("name").filterNot(Char::isISOControl).trim().take(MAX_NAME),
                value("host"),
                value("port").toIntOrNull() ?: 0,
                value("fp"),
                value("secret")
            )
            return link.takeIf { value("v") == "${LinkMessage.VERSION}" && it.isUsable() }
        }

        private fun PairLink.isUsable(): Boolean {
            val named = id.isNotBlank() && name.isNotBlank()
            val reachable = port in 1..MAX_PORT && HomeAddress.isHome(host)
            val safe = Fingerprint.isValid(fingerprint) &&
                (bytesOf(secret)?.size ?: 0) >= SECRET_BYTES
            return named && reachable && safe
        }

        internal fun bytesOf(text: String): ByteArray? = try {
            Base64.decode(text, Base64.URL_SAFE or Base64.NO_WRAP)
        } catch (@Suppress("SwallowedException") e: IllegalArgumentException) {
            null
        }
    }
}

/** Addresses inside a home network, given as numbers: names would have to be looked up. */
object HomeAddress {
    private val IPV4 = Regex("""\d{1,3}(\.\d{1,3}){3}""")
    private val IPV6 = Regex("""[0-9a-fA-F:]+(%\w+)?""")
    private const val UNIQUE_LOCAL_MASK = 0xFE
    private const val UNIQUE_LOCAL = 0xFC

    fun isHome(host: String): Boolean {
        val number = IPV4.matches(host) || (':' in host && IPV6.matches(host))
        if (!number) return false
        return runCatching { isHome(InetAddress.getByName(host)) }.getOrDefault(false)
    }

    fun isHome(address: InetAddress): Boolean = when {
        address.isLinkLocalAddress -> true

        // fc00::/7
        address is Inet6Address ->
            address.address[0].toInt() and UNIQUE_LOCAL_MASK == UNIQUE_LOCAL

        else -> address.isSiteLocalAddress
    }
}
