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
import androidx.annotation.IdRes
import androidx.core.view.isVisible
import androidx.core.view.updateLayoutParams
import androidx.recyclerview.widget.RecyclerView
import coil3.load
import com.drakeet.multitype.ItemViewBinder
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.chip.ChipGroup
import java.io.File
import org.moire.ultrasonic.R
import org.moire.ultrasonic.discs.Named
import org.moire.ultrasonic.discs.SteamGame
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleFacts
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.domain.Identifiable

/**
 * Which shelf of the Discs page is shown; music without a [kind]. With both movies and shows on
 * it, [tv] picks one of them.
 */
data class Shelves(val kind: TitleKind?, val hasBoth: Boolean = false, val tv: Boolean? = null) :
    Identifiable {
    override val id get() = "shelves"
    override val longId get() = id.hashCode().toLong()
}

class ShelvesBinder(
    private val onPick: (TitleKind?) -> Unit,
    private val onFilter: (Boolean?) -> Unit
) : ItemViewBinder<Shelves, ShelvesBinder.Holder>() {
    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val group: MaterialButtonToggleGroup = view.findViewById(R.id.shelves)
        val filter: ChipGroup = view.findViewById(R.id.shelf_filter)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup): Holder {
        val holder = Holder(inflater.inflate(R.layout.list_item_shelves, parent, false))
        holder.group.addOnButtonCheckedListener { _, id, on -> if (on) onPick(kindOf(id)) }
        FILTERS.forEach { (tv, id) ->
            holder.filter.findViewById<View>(id).setOnClickListener { onFilter(tv) }
        }
        return holder
    }

    override fun onBindViewHolder(holder: Holder, item: Shelves) {
        holder.group.check(
            when (item.kind) {
                null -> R.id.shelf_music
                TitleKind.MOVIE -> R.id.shelf_movies
                TitleKind.GAME -> R.id.shelf_games
            }
        )
        holder.filter.isVisible = item.hasBoth
        holder.filter.check(FILTERS.getValue(item.tv))
    }

    private fun kindOf(@IdRes button: Int) = when (button) {
        R.id.shelf_movies -> TitleKind.MOVIE
        R.id.shelf_games -> TitleKind.GAME
        else -> null
    }

    private companion object {
        val FILTERS =
            mapOf(null to R.id.filter_all, false to R.id.filter_movies, true to R.id.filter_tv)
    }
}

/** A movie or game: one that is owned on a disc, or one of a Steam account. */
sealed interface TitleRow : Identifiable {
    val named: Named
    val facts: TitleFacts
    val name get() = named.name

    /** What is under the name. */
    fun line(resources: Resources): String
    override val longId get() = id.hashCode().toLong()

    /** With [hasPosters] it has a place for one, empty while there is no [poster]. */
    data class Owned(
        val title: Title,
        override val facts: TitleFacts,
        val hasPosters: Boolean = false,
        val poster: File? = null
    ) : TitleRow {
        override val id get() = "title ${title.key}"
        override val named get() = title.named
        override fun line(resources: Resources) = TitleText.line(
            resources,
            title.kind,
            facts,
            title.formatName,
            title.year?.toString()
        )
    }

    data class Steam(val game: SteamGame, override val facts: TitleFacts) : TitleRow {
        override val id get() = "steam ${game.appId}"
        override val named get() = game.named
        override fun line(resources: Resources) = TitleText.line(resources, TitleKind.GAME, facts)
    }
}

/** By name and format, and for a movie its poster if they are on. */
class TitleRowBinder(private val onClick: (TitleRow) -> Unit) :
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
        holder.itemView.setOnClickListener { onClick(item) }
        holder.itemView.setOnLongClickListener {
            onClick(item)
            true
        }
    }
}
