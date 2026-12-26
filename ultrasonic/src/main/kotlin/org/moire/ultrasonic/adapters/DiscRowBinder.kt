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
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.SongText

/** A record, CD or tape, with the cover of its album if that is in the library. */
class DiscRowBinder(
    private val imageLoaderProvider: ImageLoaderProvider,
    private val onClick: (Row) -> Unit,
    private val onHold: (Row) -> Unit
) : ItemViewBinder<DiscRowBinder.Row, DiscRowBinder.Holder>() {

    data class Row(val disc: Disc, val wanted: Boolean, val album: Album?) : Identifiable {
        override val id get() = "disc $wanted ${disc.key}"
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
        val resources = holder.itemView.resources
        holder.name.text = item.disc.album
        holder.details.text = SongText.line(
            resources.getString(item.disc.format.title),
            SongText.artists(item.disc.artist),
            item.disc.year?.toString()
        )
        holder.itemView.setOnClickListener { onClick(item) }
        holder.itemView.setOnLongClickListener {
            onHold(item)
            true
        }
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
