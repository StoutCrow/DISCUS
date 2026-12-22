/*
 * ArtistListFragment.kt
 * Copyright (C) 2009-2022 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.View
import androidx.lifecycle.LiveData
import androidx.navigation.fragment.findNavController
import androidx.navigation.fragment.navArgs
import androidx.recyclerview.widget.GridLayoutManager
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.ArtistGrid
import org.moire.ultrasonic.adapters.ArtistRowBinder
import org.moire.ultrasonic.adapters.PopupMenuFactory
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.domain.Index
import org.moire.ultrasonic.model.ArtistListModel
import org.moire.ultrasonic.service.RadioStarter
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.UiModes

/**
 * Displays the list of Artists or Indexes (folders) from the media library
 */
class ArtistListFragment : EntryListFragment<ArtistOrIndex>() {

    private val popupMenuFactory: PopupMenuFactory by inject()
    private val radioStarter: RadioStarter by inject()

    /**
     * The ViewModel to use to get the data
     */
    override val listModel: ArtistListModel by viewModel()

    /**
     * The id of the main layout
     */
    override val mainLayout = R.layout.list_layout_generic

    private val navArgs: ArtistListFragmentArgs by navArgs()

    /**
     * The central function to pass a query to the model and return a LiveData object
     */
    override fun getLiveData(refresh: Boolean, append: Boolean): LiveData<List<ArtistOrIndex>> =
        listModel.getItems(navArgs.refresh || refresh)

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        setTitle(navArgs.title)
        // Round pictures side by side in Complex; Simple, and lists without pictures, keep rows.
        val grid = UiModes.profile.animations && Settings.shouldShowArtistPicture &&
            activeServerProvider.shouldUseId3Tags()
        if (grid) {
            viewManager = GridLayoutManager(context, ArtistGrid.columns(resources))
            listView?.layoutManager = viewManager
            listView?.sidePadding(GRID_EDGE_DP)
        }

        viewAdapter.register(
            ArtistRowBinder(
                { entry -> onItemClick(entry) },
                { menuItem, entry -> onContextMenuItemSelected(menuItem, entry) },
                imageLoaderProvider = imageLoaderProvider,
                activeServerProvider = activeServerProvider,
                popupMenuFactory = popupMenuFactory,
                enableSections = !grid,
                grid = grid
            )
        )
    }

    override fun onContextMenuItemSelected(
        menuItem: android.view.MenuItem,
        item: ArtistOrIndex
    ): Boolean {
        if (menuItem.itemId == R.id.menu_start_radio) {
            radioStarter.startForArtist(this, item.id, item.name)
            return true
        }
        return super.onContextMenuItemSelected(menuItem, item)
    }

    /**
     * There are different targets depending on what list we show.
     * If we are showing indexes, we need to go to TrackCollection
     * If we are showing artists, we need to go to AlbumList
     */
    override fun onItemClick(item: ArtistOrIndex) {
        // Check type
        val action = if (item is Index) {
            NavigationGraphDirections.toTrackCollection(
                id = item.id,
                name = item.name,
                parentId = item.id,
                isArtist = false
            )
        } else {
            NavigationGraphDirections.toAlbumList(
                type = AlbumListType.SORTED_BY_NAME,
                byArtist = true,
                id = item.id,
                title = item.name,
                size = 1000,
                offset = 0
            )
        }

        findNavController().navigate(action)
    }

    private companion object {
        const val GRID_EDGE_DP = 8
    }
}
