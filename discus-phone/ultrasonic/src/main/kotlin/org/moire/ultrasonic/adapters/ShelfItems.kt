/*
 * ShelfItems.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.content.res.Resources
import org.moire.ultrasonic.R
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscDetail
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.TitleDetail
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.view.ShelfCase

/** Something that is kept on a shelf, whatever kind it is. */
interface ShelfThing : Identifiable {
    val name: String
    val case: ShelfCase

    /** What is under the name when it faces out. */
    fun below(resources: Resources): String

    /** What the user has of it; empty for nothing. */
    fun note(resources: Resources): String = ""
}

/** An album as a record, CD or tape: one that is owned or wanted, or only in the library. */
data class DiscItem(
    /** In the format it stands there. */
    val disc: Disc,
    val album: Album?,
    val owned: List<DiscFormat> = emptyList(),
    val wanted: List<DiscFormat> = emptyList(),
    /** Surely not in the library: all of that has been loaded. */
    val isMissing: Boolean = false,
    val lentTo: String? = null,
    val detail: DiscDetail? = null,
    /** The user's own; it is shown before the cover. */
    val photo: Any? = null,
    /** Recently played in the last 24h ("Pulled Today" on the living shelf). */
    val isPulledToday: Boolean = false
) : ShelfThing {
    override val id get() = "disc ${disc.format} ${album?.id ?: disc.albumKey}"
    override val longId get() = longIdOf(id)
    override val name get() = disc.album
    override val case get() = when (disc.format) {
        DiscFormat.RECORD -> ShelfCase.RECORD
        DiscFormat.CD -> ShelfCase.CD
        DiscFormat.TAPE -> ShelfCase.TAPE
    }
    val isOwned get() = disc.format in owned
    val isWanted get() = disc.format in wanted
    val isBurnedCdr: Boolean
        get() = disc.format == DiscFormat.CD && (
            disc.artist.contains("mixtape", ignoreCase = true) ||
                disc.album.contains("mixtape", ignoreCase = true) ||
                disc.album.contains("cd-r", ignoreCase = true) ||
                detail?.details?.get(TitleDetail.NOTE)?.contains("mixtape", ignoreCase = true) ==
                true ||
                detail?.details?.get(TitleDetail.NOTE)?.contains("cd-r", ignoreCase = true) == true
            )

    override fun below(resources: Resources) =
        SongText.line(SongText.artists(disc.artist), disc.year?.toString())

    override fun note(resources: Resources): String {
        fun names(formats: List<DiscFormat>) =
            formats.joinToString { resources.getString(it.title) }
        return SongText.line(
            owned.takeIf { it.isNotEmpty() }
                ?.let { resources.getString(R.string.shelf_owned, names(it)) },
            wanted.takeIf { it.isNotEmpty() }
                ?.let { resources.getString(R.string.shelf_wanted, names(it)) },
            resources.getString(R.string.shelf_missing).takeIf { isMissing },
            lentTo?.let { resources.getString(R.string.loan_to, it) }
        )
    }
}

/** A thing that faces out. */
data class ShelfFront(val thing: ShelfThing) : Identifiable {
    override val id get() = "front ${thing.id}"
    override val longId get() = longIdOf(id)
}

/** A thing seen from the side. */
data class ShelfSpine(val thing: ShelfThing) : Identifiable {
    override val id get() = "spine ${thing.id}"
    override val longId get() = longIdOf(id)
}

/** Above a part of the shelf, such as a decade. */
data class ShelfHeading(val text: String) : Identifiable {
    override val id get() = "heading $text"
    override val longId get() = longIdOf(id)
}

private const val PRIME = 31L

/** Longer than a hash of the text: on a shelf of thousands two of those could be the same. */
internal fun longIdOf(id: String) = id.fold(1L) { sum, letter -> sum * PRIME + letter.code }
