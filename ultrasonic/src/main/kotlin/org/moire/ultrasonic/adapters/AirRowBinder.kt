/*
 * AirRowBinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.adapters

import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.TextView
import androidx.annotation.DrawableRes
import androidx.core.view.isVisible
import androidx.recyclerview.widget.RecyclerView
import coil3.load
import coil3.request.error
import coil3.request.placeholder
import com.drakeet.multitype.ItemViewBinder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.imageloader.WebPicture

/** A station, a podcast or an episode. */
class AirRowBinder(private val onClick: (Any) -> Unit, private val onAction: (Any) -> Unit) :
    ItemViewBinder<AirRowBinder.Row, AirRowBinder.Holder>() {
    /** [thing] is what the row is about; [art] is null for one without a place for a picture. */
    data class Row(
        override val id: String,
        val thing: Any,
        val name: String,
        val details: String,
        val art: String?,
        @DrawableRes val action: Int? = null,
        val actionName: String = ""
    ) : Identifiable {
        override val longId get() = id.hashCode().toLong()
    }

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val art: ImageView = view.findViewById(R.id.air_art)
        val name: TextView = view.findViewById(R.id.air_name)
        val details: TextView = view.findViewById(R.id.air_details)
        val action: ImageButton = view.findViewById(R.id.air_action)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_air, parent, false))

    override fun onBindViewHolder(holder: Holder, item: Row) {
        holder.name.text = item.name
        holder.details.text = item.details
        holder.details.isVisible = item.details.isNotEmpty()
        holder.art.isVisible = item.art != null
        if (item.art != null) {
            val isOnWeb = item.art.startsWith("http")
            holder.art.load(if (isOnWeb) WebPicture(item.art) else item.art.ifEmpty { null }) {
                placeholder(R.drawable.unknown_album)
                error(R.drawable.unknown_album)
            }
        }
        holder.itemView.setOnClickListener { onClick(item.thing) }
        holder.action.isVisible = item.action != null
        item.action?.let(holder.action::setImageResource)
        holder.action.contentDescription = item.actionName
        holder.action.setOnClickListener { onAction(item.thing) }
    }
}
