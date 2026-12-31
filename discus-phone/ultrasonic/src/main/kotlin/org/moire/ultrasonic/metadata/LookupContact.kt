/*
 * LookupContact.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import java.io.File
import org.moire.ultrasonic.app.UApp

/**
 * The address MusicBrainz and Wikipedia ask of every app that looks something up. The listener
 * types it; without one nothing is looked up. It is kept in a file that Android leaves out of its
 * backups, and is not in the app's own backup either.
 */
object LookupContact {
    private const val MOST = 200
    private val OK =
        Regex("""[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+|https://[!-'*-~]+""")
    private val WANTED_BY = listOf("musicbrainz.org", "wikipedia.org", "wikidata.org")

    private val file get() = File(UApp.applicationContext().noBackupFilesDir, "lookup-contact")

    /** Empty: not set. */
    var address: String
        get() = file.takeIf { it.isFile }?.readText()?.trim()?.takeIf(::isOk).orEmpty()
        set(value) {
            if (value.isBlank()) file.delete() else file.writeText(value.trim())
        }

    val isSet: Boolean get() = address.isNotEmpty()

    /** An email address or a page on the web, and nothing that could break a request. */
    fun isOk(text: String): Boolean = text.length <= MOST && OK.matches(text.trim())

    /** The name the app gives itself at [host]; the address goes only to sites that ask for it. */
    fun agent(version: String, host: String, address: String = this.address): String {
        val asks = WANTED_BY.any { host == it || host.endsWith(".$it") }
        return if (asks &&
            address.isNotEmpty()
        ) {
            "Discus/$version ( $address )"
        } else {
            "Discus/$version"
        }
    }
}
