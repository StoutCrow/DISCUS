/*
 * PageHeader.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.graphics.Bitmap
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
    val playable: Boolean = true,
    /** Instead of the cover of [entry]. */
    val picture: Bitmap? = null
) : Identifiable {
    override val id: String
        get() = "HEADER"

    override val longId: Long
        get() = -1L

    companion object {
        const val SEPARATOR = " \u00B7 "
    }
}
