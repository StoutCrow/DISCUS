/*
 * HeaderViewBinder.kt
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
import com.google.android.material.imageview.ShapeableImageView
import com.google.android.material.shape.ShapeAppearanceModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.FileUtil
import org.moire.ultrasonic.view.FilterButtonBar

/** Shows a [PageHeader] with Play and Shuffle for everything on the page. */
class HeaderViewBinder(
    private val imageLoaderProvider: ImageLoaderProvider,
    private val onPlay: (shuffle: Boolean) -> Unit,
    /** Opens what the subtitle names; null when it leads nowhere. */
    private val onSubtitle: () -> (() -> Unit)? = { null },
    private val setupSort: (FilterButtonBar) -> Unit = {}
) : ItemViewBinder<PageHeader, HeaderViewBinder.ViewHolder>() {

    class ViewHolder(itemView: View) : RecyclerView.ViewHolder(itemView) {
        val cover: ShapeableImageView = itemView.findViewById(R.id.header_cover)
        val title: TextView = itemView.findViewById(R.id.header_title)
        val subtitle: TextView = itemView.findViewById(R.id.header_subtitle)
        val details: TextView = itemView.findViewById(R.id.header_details)
        val buttons: View = itemView.findViewById(R.id.header_buttons)
        val play: View = itemView.findViewById(R.id.header_play)
        val shuffle: View = itemView.findViewById(R.id.header_shuffle)
        val sort: FilterButtonBar = itemView.findViewById(R.id.filter_button_bar)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup): ViewHolder =
        ViewHolder(inflater.inflate(R.layout.list_header_page, parent, false)).also {
            it.play.setOnClickListener { onPlay(false) }
            it.shuffle.setOnClickListener { onPlay(true) }
            setupSort(it.sort)
        }

    override fun onBindViewHolder(holder: ViewHolder, item: PageHeader) {
        holder.title.text = item.title
        holder.title.isVisible = !item.title.isNullOrEmpty()
        holder.subtitle.text = item.subtitle
        holder.subtitle.isVisible = !item.subtitle.isNullOrEmpty()
        val open = onSubtitle()
        holder.subtitle.setOnClickListener(
            open?.let { action ->
                View.OnClickListener { action() }
            }
        )
        holder.subtitle.isClickable = open != null
        holder.details.text = item.details
        holder.buttons.isVisible = item.playable
        holder.sort.isVisible = item.sortable

        val shape = if (item.round) R.style.ArtistPicture else R.style.PageCover
        holder.cover.shapeAppearanceModel =
            ShapeAppearanceModel.builder(holder.itemView.context, shape, 0).build()
        val loader = imageLoaderProvider.getImageLoader()
        if (item.artistCover != null) {
            loader.loadImage(
                view = holder.cover,
                id = item.artistCover,
                key = FileUtil.getArtistArtKey(item.title, false),
                large = false,
                size = 0,
                defaultResourceId = R.drawable.ic_contact_picture
            )
        } else {
            loader.loadImage(holder.cover, item.entry, true, 0)
        }
    }
}
