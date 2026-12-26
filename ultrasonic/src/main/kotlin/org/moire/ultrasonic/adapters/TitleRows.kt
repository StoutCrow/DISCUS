/*
 * TitleRows.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.annotation.IdRes
import androidx.core.view.isGone
import androidx.core.view.isVisible
import androidx.core.view.updateLayoutParams
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import com.google.android.material.button.MaterialButtonToggleGroup
import org.moire.ultrasonic.R
import org.moire.ultrasonic.discs.SteamGame
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.util.SongText

/** Which shelf of the Discs page is shown; music without a [kind]. */
data class Shelves(val kind: TitleKind?) : Identifiable {
    override val id get() = "shelves"
    override val longId get() = id.hashCode().toLong()
}

class ShelvesBinder(private val onPick: (TitleKind?) -> Unit) :
    ItemViewBinder<Shelves, ShelvesBinder.Holder>() {
    class Holder(val group: MaterialButtonToggleGroup) : RecyclerView.ViewHolder(group)

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup): Holder {
        val group = inflater.inflate(R.layout.list_item_shelves, parent, false)
            as MaterialButtonToggleGroup
        group.addOnButtonCheckedListener { _, id, on -> if (on) onPick(kindOf(id)) }
        return Holder(group)
    }

    override fun onBindViewHolder(holder: Holder, item: Shelves) = holder.group.check(
        when (item.kind) {
            null -> R.id.shelf_music
            TitleKind.MOVIE -> R.id.shelf_movies
            TitleKind.GAME -> R.id.shelf_games
        }
    )

    private fun kindOf(@IdRes button: Int) = when (button) {
        R.id.shelf_movies -> TitleKind.MOVIE
        R.id.shelf_games -> TitleKind.GAME
        else -> null
    }
}

/** A movie or game: one that is owned on a disc, or one of a Steam account. */
sealed interface TitleRow : Identifiable {
    val name: String
    override val longId get() = id.hashCode().toLong()

    data class Owned(val title: Title) : TitleRow {
        override val id get() = "title ${title.key}"
        override val name get() = title.name
    }

    data class Steam(val game: SteamGame) : TitleRow {
        override val id get() = "steam ${game.appId}"
        override val name get() = game.name
    }
}

/** By name and format only: no picture of it is known. */
class TitleRowBinder(private val onClick: (TitleRow) -> Unit) :
    ItemViewBinder<TitleRow, TitleRowBinder.Holder>() {
    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val name: TextView = view.findViewById(R.id.playlist_name)
        val details: TextView = view.findViewById(R.id.playlist_details)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup): Holder {
        val view = inflater.inflate(R.layout.list_item_playlist, parent, false)
        view.findViewById<View>(R.id.playlist_cover).isGone = true
        return Holder(view).also {
            (it.name.parent as View).updateLayoutParams<ViewGroup.MarginLayoutParams> {
                marginStart = 0
            }
        }
    }

    override fun onBindViewHolder(holder: Holder, item: TitleRow) {
        holder.name.text = item.name
        holder.details.isVisible = item is TitleRow.Owned
        if (item is TitleRow.Owned) {
            holder.details.text =
                SongText.line(item.title.formatName, item.title.year?.toString())
        }
        holder.itemView.setOnClickListener { onClick(item) }
        holder.itemView.setOnLongClickListener {
            onClick(item)
            true
        }
    }
}
