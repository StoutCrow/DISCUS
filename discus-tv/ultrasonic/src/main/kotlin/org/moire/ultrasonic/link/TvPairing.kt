/*
 * TvPairing.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import java.io.ByteArrayOutputStream
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64

/** The sums behind "compare a number", the same as Discus Desktop's (rooms.md). Pure. */
object TvPairing {
    private const val NONCE_BYTES = 16
    private const val DIGITS = 1_000_000L
    private const val BYTE = 0xFF
    private const val SHOWN = 4

    fun nonce() = ByteArray(NONCE_BYTES).also(SecureRandom()::nextBytes)

    fun text(bytes: ByteArray): String =
        Base64.getUrlEncoder().withoutPadding().encodeToString(bytes)

    /** Null unless it is a nonce. */
    fun bytes(text: String): ByteArray? =
        runCatching { Base64.getUrlDecoder().decode(text) }.getOrNull()
            ?.takeIf { it.size == NONCE_BYTES }

    fun commit(nonce: ByteArray) = text(sha256(nonce))

    /** Six digits from both sides' random bytes, the certificate and what the TV calls itself. */
    fun number(
        certificate: ByteArray,
        pcNonce: ByteArray,
        tvNonce: ByteArray,
        device: String,
        name: String
    ): String {
        val all = ByteArrayOutputStream()
        listOf(
            "discus-tv-pair-1".toByteArray(),
            sha256(certificate),
            pcNonce,
            tvNonce,
            device.toByteArray(),
            name.toByteArray()
        ).forEach { part ->
            // Each with its length, so that no part can pass for another.
            all.write(part.size shr Byte.SIZE_BITS)
            all.write(part.size and BYTE)
            all.write(part)
        }
        val first = sha256(all.toByteArray()).take(SHOWN)
            .fold(0L) { sum, byte -> (sum shl Byte.SIZE_BITS) or (byte.toLong() and BYTE.toLong()) }
        return (first % DIGITS).toString().padStart("$DIGITS".length - 1, '0')
    }

    private fun sha256(bytes: ByteArray) = MessageDigest.getInstance("SHA-256").digest(bytes)
}
