/*
 * TopRowBinder.kt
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
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.subsonic.ImageLoaderProvider

/** A song or an artist that was played a lot, with how much. */
class TopRowBinder(
    private val imageLoaderProvider: ImageLoaderProvider,
    private val onClick: (Row) -> Unit
) : ItemViewBinder<TopRowBinder.Row, TopRowBinder.Holder>() {

    /** [track] is the song, or the last one played by the artist. */
    data class Row(val name: String, val details: String, val track: Track, val artist: Boolean) :
        Identifiable {
        override val id get() = (if (artist) "artist " else "song ") + name + track.id
        override val longId get() = id.hashCode().toLong()
    }

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val cover: ImageView = view.findViewById(R.id.playlist_cover)
        val name: TextView = view.findViewById(R.id.playlist_name)
        val details: TextView = view.findViewById(R.id.playlist_details)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_playlist, parent, false))

    override fun onBindViewHolder(holder: Holder, item: Row) {
        holder.name.text = item.name
        holder.details.text = item.details
        holder.itemView.setOnClickListener { onClick(item) }
        val density = holder.itemView.resources.displayMetrics.density
        imageLoaderProvider.getImageLoader().loadImage(
            holder.cover,
            item.track,
            false,
            0,
            decodeCap = (COVER_DP * density).toInt()
        )
    }

    private companion object {
        const val COVER_DP = 56
    }
}
