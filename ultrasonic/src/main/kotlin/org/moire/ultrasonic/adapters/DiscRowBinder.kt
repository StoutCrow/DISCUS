/*
 * DiscRowBinder.kt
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
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.SongText

/** A record, CD or tape as a line of text, with the cover of its album if that is there. */
class DiscRowBinder(
    private val imageLoaderProvider: ImageLoaderProvider,
    private val taps: ShelfTaps
) : ItemViewBinder<DiscItem, DiscRowBinder.Holder>() {
    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val cover: ImageView = view.findViewById(R.id.playlist_cover)
        val name: TextView = view.findViewById(R.id.playlist_name)
        val details: TextView = view.findViewById(R.id.playlist_details)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_playlist, parent, false))

    override fun onBindViewHolder(holder: Holder, item: DiscItem) {
        val resources = holder.itemView.resources
        holder.name.text = item.name
        // What is had of it goes first: the end of a long line is cut off.
        holder.details.text = SongText.line(item.note(resources), item.below(resources))
        taps.attach(holder.itemView, item)
        imageLoaderProvider.getImageLoader().loadImage(
            holder.cover,
            item.album,
            false,
            0,
            decodeCap = (COVER_DP * resources.displayMetrics.density).toInt()
        )
    }

    private companion object {
        const val COVER_DP = 56
    }
}
