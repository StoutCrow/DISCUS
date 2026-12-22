/*
 * LibraryShelves.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.view.LayoutInflater
import android.view.View
import android.widget.LinearLayout
import android.widget.TextView
import androidx.annotation.StringRes
import androidx.core.view.children
import androidx.core.view.isVisible
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import kotlin.math.abs
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.ShelfAdapter
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.view.SortOrder

/**
 * The album shelves of the Library home, as rows of covers; a shelf's title opens the full
 * list. With a [featured] place (Complex mode) the first shelf goes there with large covers,
 * and [onFront] hears which album is in front. A shelf with nothing to show stays hidden.
 */
class LibraryShelves(
    container: LinearLayout,
    private val featured: LinearLayout?,
    private val albums: LibraryAlbums,
    imageLoaderProvider: ImageLoaderProvider,
    onOpenAll: (title: Int, order: SortOrder) -> Unit,
    onAlbumClick: (Album) -> Unit
) {
    var onFront: (Album) -> Unit = {}

    private val shelves = listOf(
        Shelf(R.string.main_albums_newest, AlbumListType.NEWEST, SortOrder.NEWEST),
        Shelf(R.string.main_albums_recent, AlbumListType.RECENT, SortOrder.RECENT),
        Shelf(R.string.main_albums_frequent, AlbumListType.FREQUENT, SortOrder.FREQUENT),
        Shelf(R.string.library_random_albums, AlbumListType.RANDOM, SortOrder.RANDOM)
    )

    private class Shelf(@StringRes val title: Int, val type: AlbumListType, val order: SortOrder) {
        lateinit var view: View
        lateinit var adapter: ShelfAdapter
    }

    /** A phone that lies down is too low for the largest covers and their titles. */
    private val largeCoverDp =
        if (container.resources.configuration.screenHeightDp < LOW_SCREEN_DP) {
            LOW_COVER_DP
        } else {
            LARGE_COVER_DP
        }

    init {
        val inflater = LayoutInflater.from(container.context)
        shelves.forEachIndexed { i, shelf ->
            val large = i == 0 && featured != null
            val parent = if (large) featured!! else container
            shelf.view = inflater.inflate(R.layout.library_shelf, parent, false)
            shelf.view.findViewById<TextView>(R.id.shelf_title).apply {
                setText(shelf.title)
                setOnClickListener { onOpenAll(shelf.title, shelf.order) }
            }
            val coverDp = if (large) largeCoverDp else COVER_DP
            shelf.adapter = ShelfAdapter(imageLoaderProvider, coverDp, onAlbumClick)
            shelf.view.findViewById<RecyclerView>(R.id.shelf_list).apply {
                layoutManager = LinearLayoutManager(context, RecyclerView.HORIZONTAL, false)
                adapter = shelf.adapter
                setHasFixedSize(true)
                if (large) followFront(this, shelf.adapter)
            }
            shelf.view.isVisible = false
            parent.addView(shelf.view)
        }
    }

    /** The album in front stays full size; those beside it are a little smaller. */
    private fun followFront(list: RecyclerView, adapter: ShelfAdapter) {
        var front: Album? = null
        fun update() {
            val start = list.paddingStart
            list.children.forEach { child ->
                val away = (abs(child.left - start).toFloat() / child.width).coerceAtMost(1f)
                child.pivotX = 0f
                child.pivotY = child.height.toFloat()
                child.scaleX = 1f - SHRINK * away
                child.scaleY = child.scaleX
            }
            if (list.scrollState != RecyclerView.SCROLL_STATE_IDLE) return
            val nearest = list.children.minByOrNull { abs(it.left - start) } ?: return
            val album = adapter.albumAt(list.getChildAdapterPosition(nearest)) ?: return
            if (album.id != front?.id) {
                front = album
                onFront(album)
            }
        }
        list.addOnScrollListener(object : RecyclerView.OnScrollListener() {
            override fun onScrolled(recyclerView: RecyclerView, dx: Int, dy: Int) = update()
            override fun onScrollStateChanged(recyclerView: RecyclerView, state: Int) = update()
        })
        list.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> update() }
    }

    /**
     * Loads every shelf from the active server; call again after a server switch.
     * [onFirst] gets the first shelf's albums, whose covers the tiles use.
     */
    suspend fun load(onFirst: suspend (List<Album>) -> Unit) {
        shelves.forEachIndexed { i, shelf ->
            val found = albums.load(shelf.type, SHELF_SIZE)
            shelf.adapter.submit(found)
            shelf.view.isVisible = found.isNotEmpty()
            if (i == 0) onFirst(found)
        }
    }

    private companion object {
        const val SHELF_SIZE = 15
        const val COVER_DP = 128
        const val LARGE_COVER_DP = 208
        const val LOW_COVER_DP = 144
        const val LOW_SCREEN_DP = 480
        const val SHRINK = 0.12f
    }
}
