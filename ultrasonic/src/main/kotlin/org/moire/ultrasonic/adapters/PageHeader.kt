/*
 * PageHeader.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.MusicDirectory

/**
 * The top of an artist, album, playlist or genre: a large picture, then what it is. The picture
 * is that of the artist ([artistCover]) or else the cover of [entry].
 */
data class PageHeader(
    val title: String?,
    val subtitle: String? = null,
    val details: String = "",
    val entry: MusicDirectory.Child? = null,
    val artistCover: String? = null,
    val round: Boolean = false,
    /** Whether the list under it has something to sort. */
    val sortable: Boolean = false,
    val playable: Boolean = true
) : Identifiable {
    override val id: String
        get() = "HEADER"

    override val longId: Long
        get() = -1L

    companion object {
        const val SEPARATOR = " \u00B7 "
    }
}
