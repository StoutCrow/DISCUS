/*
 * DiscRowBinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.graphics.drawable.GradientDrawable
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.TextView
import androidx.recyclerview.widget.RecyclerView
import coil3.dispose
import coil3.load
import com.drakeet.multitype.ItemViewBinder
import kotlinx.coroutines.Job
import org.moire.ultrasonic.R
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.SongText

/** A record, CD or tape as a line of text, with the cover of its album if that is there. */
class DiscRowBinder(
    private val imageLoaderProvider: ImageLoaderProvider,
    private val taps: ShelfTaps
) : ItemViewBinder<DiscItem, DiscRowBinder.Holder>() {
    /** Applies subtle case shadow and glossy highlight when true. */
    var skeuomorphic: Boolean = true

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val cover: ImageView = view.findViewById(R.id.playlist_cover)
        val name: TextView = view.findViewById(R.id.playlist_name)
        val details: TextView = view.findViewById(R.id.playlist_details)
        val gloss: GradientDrawable = GradientDrawable(
            GradientDrawable.Orientation.TOP_BOTTOM,
            intArrayOf(GLOSS_TOP, GLOSS_MID, GLOSS_CLEAR)
        ).apply {
            val density = view.resources.displayMetrics.density
            cornerRadius = CORNER_DP * density
            setStroke(density.toInt().coerceAtLeast(1), GLOSS_EDGE)
        }
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_playlist, parent, false))

    override fun onBindViewHolder(holder: Holder, item: DiscItem) {
        val resources = holder.itemView.resources
        val density = resources.displayMetrics.density
        holder.cover.elevation = if (skeuomorphic) CASE_ELEVATION_DP * density else 0f
        holder.cover.foreground = if (skeuomorphic) holder.gloss else null
        holder.name.text = item.name
        // What is had of it goes first: the end of a long line is cut off.
        holder.details.text = SongText.line(item.note(resources), item.below(resources))
        taps.attach(holder.itemView, item)
        // One of the two loaders may still be busy with what stood there before.
        holder.cover.dispose()
        if (item.photo != null) {
            (holder.cover.getTag(R.id.cover_load_job) as? Job)?.cancel()
            holder.cover.load(item.photo)
            return
        }
        imageLoaderProvider.getImageLoader().loadImage(
            holder.cover,
            item.album,
            false,
            0,
            decodeCap = (COVER_DP * density).toInt()
        )
    }

    private companion object {
        const val COVER_DP = 56
        const val CORNER_DP = 8f
        const val CASE_ELEVATION_DP = 3f
        const val GLOSS_TOP = 0x33FFFFFF
        const val GLOSS_MID = 0x0AFFFFFF
        const val GLOSS_CLEAR = 0x00FFFFFF
        const val GLOSS_EDGE = 0x28FFFFFF
    }
}
