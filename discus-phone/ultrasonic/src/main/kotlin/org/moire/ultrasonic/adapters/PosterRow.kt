/*
 * PosterRow.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import androidx.core.view.isVisible
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Identifiable

/** Under the movies: the credit TMDB asks for, or without posters a way to get them. */
data class PosterRow(val isOn: Boolean) : Identifiable {
    override val id get() = "posters"
    override val longId get() = id.hashCode().toLong()
}

class PosterRowBinder(private val onClick: (PosterRow) -> Unit) :
    ItemViewBinder<PosterRow, PosterRowBinder.Holder>() {
    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val credit: View = view.findViewById(R.id.tmdb_credit)
        val offer: View = view.findViewById(R.id.poster_offer)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_posters, parent, false))

    override fun onBindViewHolder(holder: Holder, item: PosterRow) {
        holder.credit.isVisible = item.isOn
        holder.offer.isVisible = !item.isOn
        holder.offer.setOnClickListener { onClick(item) }
        holder.itemView.setOnClickListener { onClick(item) }
    }
}
