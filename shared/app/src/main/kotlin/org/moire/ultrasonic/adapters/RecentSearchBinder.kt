/*
 * RecentSearchBinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Identifiable

/** An earlier search: a tap searches again, the cross forgets it. */
class RecentSearchBinder(
    private val onClick: (String) -> Unit,
    private val onRemove: (String) -> Unit
) : ItemViewBinder<RecentSearchBinder.RecentSearch, RecentSearchBinder.Holder>() {

    data class RecentSearch(val query: String) : Identifiable {
        override val id get() = "recent $query"
    }

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val query: TextView = view.findViewById(R.id.recent_query)
        val remove: View = view.findViewById(R.id.recent_remove)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_recent_search, parent, false))

    override fun onBindViewHolder(holder: Holder, item: RecentSearch) {
        holder.query.text = item.query
        holder.itemView.setOnClickListener { onClick(item.query) }
        holder.remove.setOnClickListener { onRemove(item.query) }
        holder.remove.contentDescription =
            holder.itemView.context.getString(R.string.search_recent_remove, item.query)
    }
}
