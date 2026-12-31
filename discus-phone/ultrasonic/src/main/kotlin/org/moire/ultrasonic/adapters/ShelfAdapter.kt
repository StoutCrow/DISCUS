/*
 * ShelfAdapter.kt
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
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.ReleaseLabels
import org.moire.ultrasonic.util.SongText

/** Album covers of [coverDp] on a Library shelf. */
class ShelfAdapter(
    private val imageLoaderProvider: ImageLoaderProvider,
    private val coverDp: Int,
    private val onClick: (Album) -> Unit
) : RecyclerView.Adapter<ShelfAdapter.Holder>() {
    private var albums: List<Album> = emptyList()

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val cover: ImageView = view.findViewById(R.id.shelf_cover)
        val album: TextView = view.findViewById(R.id.shelf_album)
        val artist: TextView = view.findViewById(R.id.shelf_artist)
    }

    @Suppress("NotifyDataSetChanged") // a whole new shelf replaces the old one
    fun submit(newAlbums: List<Album>) {
        albums = newAlbums
        notifyDataSetChanged()
    }

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int): Holder {
        val view = LayoutInflater.from(parent.context)
            .inflate(R.layout.library_shelf_item, parent, false)
        return Holder(view).also { holder ->
            val px = coverPx(view)
            holder.cover.layoutParams.apply {
                width = px
                height = px
            }
            view.layoutParams.width = px + view.paddingStart + view.paddingEnd
            view.setOnClickListener {
                albums.getOrNull(holder.bindingAdapterPosition)?.let(onClick)
            }
        }
    }

    override fun getItemCount() = albums.size

    private fun coverPx(view: View) = (coverDp * view.resources.displayMetrics.density).toInt()

    override fun onBindViewHolder(holder: Holder, position: Int) {
        val album = albums[position]
        val (name, below) = SongText.albumLines(holder.itemView.resources, album)
        holder.album.text = name
        // What it is comes first, because a long line loses its end.
        holder.artist.text = SongText.line(ReleaseLabels.of(album).text, below)
        // Decode near the shown size, not the full cover.
        val px = coverPx(holder.cover)
        imageLoaderProvider.getImageLoader().loadImage(
            holder.cover,
            album,
            false,
            0,
            R.drawable.unknown_album,
            decodeCap = px
        )
    }
}
