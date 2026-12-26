/*
 * StatRowBinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.adapters

import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import com.google.android.material.progressindicator.LinearProgressIndicator
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Identifiable

/** A figure with what it is about, or the small [isHeading] over some of them. */
class StatRowBinder(private val onClick: (Any) -> Unit = {}) :
    ItemViewBinder<StatRowBinder.Row, StatRowBinder.Holder>() {
    /** [part], from 0 to 1, draws a bar. [place] tells rows of the same name apart. */
    data class Row(
        val place: String,
        val name: String,
        val value: String = "",
        val details: String = "",
        val part: Float? = null,
        val isHeading: Boolean = false,
        /** What a tap is about. */
        val thing: Any? = null
    ) : Identifiable {
        override val id get() = "stat $place $name"
        override val longId get() = id.hashCode().toLong()
    }

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val name: TextView = view.findViewById(R.id.stat_name)
        val value: TextView = view.findViewById(R.id.stat_value)
        val details: TextView = view.findViewById(R.id.stat_details)
        val bar: LinearProgressIndicator = view.findViewById(R.id.stat_bar)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_stat, parent, false))

    override fun onBindViewHolder(holder: Holder, item: Row) {
        holder.name.text = item.name
        holder.name.alpha = if (item.isHeading) QUIET else 1f
        holder.name.isAccessibilityHeading = item.isHeading
        holder.value.text = item.value
        holder.details.text = item.details
        holder.details.isVisible = item.details.isNotEmpty()
        holder.itemView.setOnClickListener { item.thing?.let(onClick) }
        holder.itemView.isClickable = item.thing != null
        holder.bar.isVisible = item.part != null
        holder.bar.progress = ((item.part ?: 0f) * holder.bar.max).toInt()
    }

    private companion object {
        const val QUIET = 0.7f
    }
}
