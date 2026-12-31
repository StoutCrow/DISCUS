/*
 * PlaylistRowBinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.graphics.Bitmap
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.subsonic.ImageLoaderProvider

/** What a playlist's row shows beyond its name. */
data class PlaylistPreview(val songs: Int, val cover: Track?, val picture: Bitmap? = null)

class PlaylistRowBinder(
    private val scope: CoroutineScope,
    private val imageLoaderProvider: ImageLoaderProvider,
    private val nameOf: (Playlist) -> String,
    private val previewOf: suspend (Playlist) -> PlaylistPreview?,
    private val onClick: (Playlist) -> Unit,
    private val openMenu: (View, Playlist) -> Unit
) : ItemViewBinder<Playlist, PlaylistRowBinder.Holder>(),
    SectionedBinder {

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val cover: ImageView = view.findViewById(R.id.playlist_cover)
        val name: TextView = view.findViewById(R.id.playlist_name)
        val details: TextView = view.findViewById(R.id.playlist_details)
        var job: Job? = null
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_playlist, parent, false))

    override fun onBindViewHolder(holder: Holder, item: Playlist) {
        holder.name.text = nameOf(item)
        showDetails(holder, item.songCount.toIntOrNull())
        showCover(holder, null)
        holder.itemView.setOnClickListener { onClick(item) }
        holder.itemView.setOnLongClickListener { view ->
            openMenu(view, item)
            true
        }
        holder.job?.cancel()
        holder.job = scope.launch {
            val preview = previewOf(item) ?: return@launch
            showDetails(holder, preview.songs)
            if (preview.picture == null) {
                showCover(holder, preview.cover)
            } else {
                imageLoaderProvider.getImageLoader().showPicture(holder.cover, preview.picture)
            }
        }
    }

    private fun showDetails(holder: Holder, songs: Int?) {
        holder.details.text = songs
            ?.let { holder.itemView.resources.getQuantityString(R.plurals.n_songs, it, it) }
        holder.details.isVisible = songs != null
    }

    private fun showCover(holder: Holder, track: Track?) {
        val density = holder.itemView.resources.displayMetrics.density
        imageLoaderProvider.getImageLoader()
            .loadImage(holder.cover, track, false, 0, decodeCap = (COVER_DP * density).toInt())
    }

    override fun onViewRecycled(holder: Holder) {
        holder.job?.cancel()
    }

    override fun getSectionName(item: Identifiable): String =
        (item as? Playlist)?.name?.take(1)?.uppercase().orEmpty()

    private companion object {
        const val COVER_DP = 56
    }
}
