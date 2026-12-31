/*
 * TitleRows.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.content.res.Resources
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.core.view.updateLayoutParams
import androidx.recyclerview.widget.RecyclerView
import coil3.load
import com.drakeet.multitype.ItemViewBinder
import java.io.File
import org.moire.ultrasonic.R
import org.moire.ultrasonic.air.AudioBook
import org.moire.ultrasonic.discs.Named
import org.moire.ultrasonic.discs.SteamGame
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleDetail
import org.moire.ultrasonic.discs.TitleFacts
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.view.ShelfCase

/** A movie or game: one that is owned on a disc, or one of a Steam account. */
sealed interface TitleRow : ShelfThing {
    val named: Named
    val facts: TitleFacts
    override val name get() = named.name
    override val case get() = ShelfCase.BOX
    override fun below(resources: Resources) =
        TitleText.line(resources, named.kind, facts, by, named.year?.toString())

    val by: String? get() = null

    /** What is under the name. */
    fun line(resources: Resources): String
    override val longId get() = longIdOf(id)

    /** With [hasPosters] it has a place for one, empty while there is no [poster]. */
    data class Owned(
        val title: Title,
        override val facts: TitleFacts,
        val hasPosters: Boolean = false,
        /** A file, or an address. */
        val poster: Any? = null,
        val lentTo: String? = null
    ) : TitleRow {
        override val id get() = "title ${title.key}"
        override val named get() = title.named
        override val by get() = title.by
        override fun line(resources: Resources) = SongText.line(
            about(resources),
            title.details[TitleDetail.SEASON_EPISODE],
            title.details[TitleDetail.SERIES],
            title.details[TitleDetail.PAIRED_TO]
                ?.let { resources.getString(R.string.kind_paired_is, it) },
            title.details[TitleDetail.STORAGE],
            title.details[TitleDetail.BATTERY]
                ?.let { resources.getString(R.string.kind_battery_is, it) },
            title.details[TitleDetail.WARRANTY]
                ?.let { resources.getString(R.string.kind_warranty_is, it) },
            title.details[TitleDetail.CONDITION],
            note(resources)
        )

        /** Without its details. */
        fun about(resources: Resources) = TitleText.line(
            resources,
            title.kind,
            facts,
            title.by,
            title.formatName,
            title.year?.toString(),
            title.count.takeIf { it > 1 }?.let { "\u00D7$it" }
        )

        override fun note(resources: Resources) =
            lentTo?.let { resources.getString(R.string.loan_to, it) }.orEmpty()
    }

    /** An audiobook on this phone. */
    data class Audio(val book: AudioBook, override val facts: TitleFacts) : TitleRow {
        override val id get() = "audio ${book.id}"
        override val named get() = book.named
        override val by get() = book.by

        override fun line(resources: Resources) = TitleText.line(
            resources,
            TitleKind.BOOK,
            facts,
            by,
            TitleKind.BOOK.formats["audiobook"],
            SongText.length(resources, book.seconds.toLong())
        )
    }

    data class Steam(val game: SteamGame, override val facts: TitleFacts) : TitleRow {
        override val id get() = "steam ${game.appId}"
        override val named get() = game.named
        override fun line(resources: Resources) = TitleText.line(resources, TitleKind.GAME, facts)
    }
}

/** By name and format, and for a movie its poster if they are on. */
class TitleRowBinder(private val taps: ShelfTaps) :
    ItemViewBinder<TitleRow, TitleRowBinder.Holder>() {
    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val name: TextView = view.findViewById(R.id.playlist_name)
        val details: TextView = view.findViewById(R.id.playlist_details)
        val poster: ImageView = view.findViewById(R.id.playlist_cover)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup): Holder {
        val view = inflater.inflate(R.layout.list_item_playlist, parent, false)
        return Holder(view).also {
            it.poster.updateLayoutParams {
                width = view.resources.getDimensionPixelSize(R.dimen.poster_width)
                height = view.resources.getDimensionPixelSize(R.dimen.poster_height)
            }
        }
    }

    override fun onBindViewHolder(holder: Holder, item: TitleRow) {
        holder.name.text = item.name
        holder.details.text = item.line(holder.itemView.resources)
        holder.details.isVisible = holder.details.text.isNotEmpty()
        val owned = item as? TitleRow.Owned
        holder.poster.isVisible = owned?.hasPosters == true
        (holder.name.parent as View).updateLayoutParams<ViewGroup.MarginLayoutParams> {
            marginStart = if (holder.poster.isVisible) {
                holder.itemView.resources.getDimensionPixelSize(R.dimen.poster_gap)
            } else {
                0
            }
        }
        // Without one this also clears what the row showed before.
        holder.poster.load(owned?.poster)
        taps.attach(holder.itemView, item)
    }
}
