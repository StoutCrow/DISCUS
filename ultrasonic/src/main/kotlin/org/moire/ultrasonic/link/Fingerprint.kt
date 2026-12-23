/*
 * Fingerprint.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import android.annotation.SuppressLint
import android.util.Base64
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.X509TrustManager

/** SHA-256 of a whole certificate, as base64url without padding. */
object Fingerprint {
    private const val BYTES = 32

    fun of(certificate: X509Certificate): String = Base64.encodeToString(
        MessageDigest.getInstance("SHA-256").digest(certificate.encoded),
        Base64.URL_SAFE or Base64.NO_WRAP or Base64.NO_PADDING
    )

    fun isValid(text: String) = PairLink.bytesOf(text)?.size == BYTES

    fun same(one: String, other: String): Boolean {
        val bytes = PairLink.bytesOf(one) ?: return false
        return MessageDigest.isEqual(bytes, PairLink.bytesOf(other))
    }
}

/**
 * Trusts the one certificate the user scanned and no other. A PC at home has no name that an
 * authority could vouch for, so who signed it and what it is called don't matter.
 */
@SuppressLint("CustomX509TrustManager") // stricter than the system's, not looser
class PinnedTrust(private val fingerprint: String) : X509TrustManager {
    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val shown = chain?.firstOrNull() ?: throw CertificateException("No certificate")
        if (!Fingerprint.same(Fingerprint.of(shown), fingerprint)) {
            throw CertificateException("Not the certificate this device was paired with")
        }
    }

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?): Unit =
        throw CertificateException("This side never listens")

    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
}
