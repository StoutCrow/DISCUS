/*
 * SectionBinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.TextView
import androidx.annotation.StringRes
import androidx.core.view.isGone
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Identifiable

/** The heading of a part of a list, with what is in it and one thing to do with all of it. */
class SectionBinder(private val onAction: (Section) -> Unit) :
    ItemViewBinder<SectionBinder.Section, SectionBinder.Holder>() {

    data class Section(
        @StringRes val title: Int,
        val details: String,
        @StringRes val action: Int?
    ) : Identifiable {
        override val id get() = "section $title"
        override val longId get() = -title.toLong()
    }

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val title: TextView = view.findViewById(R.id.section_title)
        val details: TextView = view.findViewById(R.id.section_details)
        val action: Button = view.findViewById(R.id.section_action)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_section, parent, false))

    override fun onBindViewHolder(holder: Holder, item: Section) {
        holder.title.setText(item.title)
        holder.details.text = item.details
        holder.details.isGone = item.details.isEmpty()
        holder.action.isGone = item.action == null
        item.action?.let(holder.action::setText)
        holder.action.setOnClickListener { onAction(item) }
    }
}
