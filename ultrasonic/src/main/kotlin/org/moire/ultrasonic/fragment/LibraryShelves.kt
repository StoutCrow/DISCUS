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
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.ShelfAdapter
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.view.SortOrder
import timber.log.Timber

/**
 * The album shelves at the top of the Library home: Recently Added and Recently Played, as
 * rows of covers. Its title opens the full list. A shelf with nothing to show (offline, a new server) stays hidden.
 */
class LibraryShelves(
    private val container: LinearLayout,
    private val musicServiceFactory: MusicServiceFactory,
    private val activeServerProvider: ActiveServerProvider,
    imageLoaderProvider: ImageLoaderProvider,
    onOpenAll: (title: Int, order: SortOrder) -> Unit,
    onAlbumClick: (Album) -> Unit
) {
    private val shelves = listOf(
        Shelf(R.string.main_albums_newest, AlbumListType.NEWEST, SortOrder.NEWEST),
        Shelf(R.string.main_albums_recent, AlbumListType.RECENT, SortOrder.RECENT)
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
            shelf.adapter = ShelfAdapter(imageLoaderProvider, onAlbumClick)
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
            val albums = fetch(shelf.type)
            shelf.adapter.submit(albums)
            shelf.view.isVisible = albums.isNotEmpty()
        }
    }

    private suspend fun fetch(type: AlbumListType): List<Album> = withContext(Dispatchers.IO) {
        if (activeServerProvider.isOffline()) return@withContext emptyList()
        try {
            val service = musicServiceFactory.getMusicService()
            if (activeServerProvider.shouldUseId3Tags()) {
                service.getAlbumList2(type, SHELF_SIZE, 0, null, null)
            } else {
                service.getAlbumList(type, SHELF_SIZE, 0, null)
            }
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (all: Exception) {
            Timber.w(all, "Could not load the %s shelf", type)
            emptyList()
        }
    }

    private companion object {
        const val SHELF_SIZE = 15
    }
}
