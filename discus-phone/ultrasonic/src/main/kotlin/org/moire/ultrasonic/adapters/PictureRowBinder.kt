/*
 * PictureRowBinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.adapters

import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.recyclerview.widget.RecyclerView
import coil3.load
import com.drakeet.multitype.ItemViewBinder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.diary.DiaryPicture
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.util.SongText

/** A ticket or photo as wide as the page, with what was written under it. */
class PictureRowBinder(private val onClick: (DiaryPicture) -> Unit) :
    ItemViewBinder<PictureRowBinder.Row, PictureRowBinder.Holder>() {
    data class Row(val picture: DiaryPicture) : Identifiable {
        override val id get() = "picture ${picture.name}"
        override val longId get() = id.hashCode().toLong()
    }

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val image: ImageView = view.findViewById(R.id.diary_image)
        val text: TextView = view.findViewById(R.id.diary_caption)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_picture, parent, false))

    override fun onBindViewHolder(holder: Holder, item: Row) {
        val picture = item.picture
        val context = holder.itemView.context
        val kind = context.getString(
            if (picture.isTicket) R.string.diary_ticket else R.string.diary_photo
        )
        val missing = context.getString(R.string.diary_not_synced).takeIf { picture.file == null }
        holder.image.isVisible = picture.file != null
        holder.image.load(picture.file)
        holder.text.text = SongText.line(kind, picture.caption, missing)
        holder.itemView.setOnClickListener { onClick(picture) }
    }
}
