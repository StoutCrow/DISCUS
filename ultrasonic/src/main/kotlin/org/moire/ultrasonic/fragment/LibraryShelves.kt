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
import androidx.core.view.isVisible
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.ShelfAdapter
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.view.SortOrder

/**
 * The album shelves of Home, as rows of covers; a shelf's title opens the full list. A shelf
 * with nothing to show stays hidden.
 */
class LibraryShelves(
    container: LinearLayout,
    private val albums: LibraryAlbums,
    imageLoaderProvider: ImageLoaderProvider,
    onOpenAll: (title: Int, order: SortOrder) -> Unit,
    onAlbumClick: (Album) -> Unit
) {
    private val shelves = listOf(
        Shelf(R.string.main_albums_newest, AlbumListType.NEWEST, SortOrder.NEWEST),
        Shelf(R.string.main_albums_frequent, AlbumListType.FREQUENT, SortOrder.FREQUENT),
        Shelf(R.string.library_random_albums, AlbumListType.RANDOM, SortOrder.RANDOM)
    )

    private class Shelf(@StringRes val title: Int, val type: AlbumListType, val order: SortOrder) {
        lateinit var view: View
        lateinit var adapter: ShelfAdapter
    }

    init {
        val inflater = LayoutInflater.from(container.context)
        shelves.forEach { shelf ->
            shelf.view = inflater.inflate(R.layout.library_shelf, container, false)
            shelf.view.findViewById<TextView>(R.id.shelf_title).apply {
                setText(shelf.title)
                setOnClickListener { onOpenAll(shelf.title, shelf.order) }
            }
            shelf.adapter = ShelfAdapter(imageLoaderProvider, COVER_DP, onAlbumClick)
            shelf.view.findViewById<RecyclerView>(R.id.shelf_list).apply {
                layoutManager = LinearLayoutManager(context, RecyclerView.HORIZONTAL, false)
                adapter = shelf.adapter
                setHasFixedSize(true)
            }
            shelf.view.isVisible = false
            container.addView(shelf.view)
        }
    }

    /** Loads every shelf from the active server; call again after a server switch. */
    suspend fun load() {
        shelves.forEach { shelf ->
            val found = albums.load(shelf.type, SHELF_SIZE)
            shelf.adapter.submit(found)
            shelf.view.isVisible = found.isNotEmpty()
        }
    }

    private companion object {
        const val SHELF_SIZE = 15
        const val COVER_DP = 128
    }
}
