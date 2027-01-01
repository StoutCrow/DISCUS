/*
 * GenreTileBinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.view.LayoutInflater
import android.view.ViewGroup
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Genre
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.subsonic.ImageLoaderProvider

/** A genre as a tile, with the cover [coverOf] finds for it (none in Simple mode). */
class GenreTileBinder(
    private val scope: CoroutineScope,
    private val imageLoaderProvider: ImageLoaderProvider,
    private val coverOf: suspend (Genre) -> Album?,
    private val onClick: (Genre) -> Unit
) : ItemViewBinder<Genre, GenreTileBinder.Holder>(),
    SectionedBinder {

    class Holder(val tile: LibraryTile) : RecyclerView.ViewHolder(tile.view) {
        var job: Job? = null
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(LibraryTile.create(parent))

    override fun onBindViewHolder(holder: Holder, item: Genre) {
        holder.tile.show(item.name)
        holder.itemView.setOnClickListener { onClick(item) }
        holder.job?.cancel()
        holder.job = scope.launch {
            coverOf(item)?.let { holder.tile.showCover(imageLoaderProvider.getImageLoader(), it) }
        }
    }

    override fun onViewRecycled(holder: Holder) {
        holder.job?.cancel()
    }

    override fun getSectionName(item: Identifiable): String =
        (item as? Genre)?.name?.take(1)?.uppercase().orEmpty()
}
