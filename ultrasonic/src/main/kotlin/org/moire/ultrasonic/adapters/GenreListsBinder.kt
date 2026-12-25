/*
 * GenreListsBinder.kt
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
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.subsonic.ImageLoaderProvider

/** The playlists of single genres, which some servers and apps make by the dozen, as one row. */
data class GenreLists(val lists: List<Playlist>) : Identifiable {
    override val id = "GENRE_LISTS"

    companion object {
        private const val PREFIX = "Genre - "
        private const val FEWEST = 3

        fun isOne(list: Playlist) = list.name.startsWith(PREFIX, ignoreCase = true)

        /** The genre alone, for a list where every row is one. */
        fun genreOf(list: Playlist) = if (isOne(list)) list.name.drop(PREFIX.length) else list.name

        /** [all] with those of genres in one row at the end, unless they are few. */
        fun fold(all: List<Playlist>): List<Identifiable> {
            val (genres, own) = all.partition(::isOne)
            return if (genres.size < FEWEST) all else own + GenreLists(genres)
        }
    }
}

class GenreListsBinder(
    private val scope: CoroutineScope,
    private val imageLoaderProvider: ImageLoaderProvider,
    private val previewOf: suspend (Playlist) -> PlaylistPreview?,
    private val onClick: () -> Unit
) : ItemViewBinder<GenreLists, GenreListsBinder.Holder>() {

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val covers: List<ImageView> = listOf(
            R.id.genres_front,
            R.id.genres_middle,
            R.id.genres_back
        )
            .map(view::findViewById)
        val names: TextView = view.findViewById(R.id.genres_names)
        var job: Job? = null
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_genre_lists, parent, false))

    override fun onBindViewHolder(holder: Holder, item: GenreLists) {
        val shown = item.lists.take(holder.covers.size)
        holder.names.text = holder.itemView.context.getString(
            R.string.playlist_genres_more,
            shown.joinToString(", ", transform = GenreLists::genreOf)
        )
        holder.itemView.setOnClickListener { onClick() }
        holder.job?.cancel()
        holder.job = scope.launch {
            val size = holder.itemView.resources.getDimensionPixelSize(R.dimen.list_cover)
            shown.zip(holder.covers).forEach { (list, view) ->
                val cover = previewOf(list)?.cover
                imageLoaderProvider.getImageLoader()
                    .loadImage(view, cover, false, 0, decodeCap = size)
            }
        }
    }

    override fun onViewRecycled(holder: Holder) {
        holder.job?.cancel()
    }
}
