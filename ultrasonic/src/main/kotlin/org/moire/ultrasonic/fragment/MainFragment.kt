/*
 * MainFragment.kt
 * Copyright (C) 2009-2022 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContracts
import androidx.lifecycle.lifecycleScope
import androidx.navigation.ActionOnlyNavDirections
import androidx.navigation.NavDirections
import androidx.navigation.fragment.findNavController
import com.google.android.material.snackbar.Snackbar
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.koin.androidx.scope.ScopeFragment
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.ServerSetting
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.RadioStarter
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.LayoutType
import org.moire.ultrasonic.util.LibraryLayout
import org.moire.ultrasonic.util.SdCardLibraryScanner
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.view.SortOrder
import org.moire.ultrasonic.view.ViewCapabilities

/**
 * The library home: one row per kind of list (LibraryTab). Each row opens its own screen;
 * Search lives in the bottom bar.
 */
class MainFragment : ScopeFragment() {

    private val sdCardLibraryScanner: SdCardLibraryScanner by inject()
    private val sdCardLibraryDao: SdCardLibraryDao by inject()
    private val activeServerProvider: ActiveServerProvider by inject()
    private val radioStarter: RadioStarter by inject()
    private val musicServiceFactory: MusicServiceFactory by inject()
    private val imageLoaderProvider: ImageLoaderProvider by inject()

    // Asked once ever (Settings.sdCardPermissionAsked). After a refusal, a message offers
    // Android settings, and Settings keeps an "Allow access to music files" row.
    private val requestSdCardPermission = registerForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions()
    ) { results ->
        if (results[SdCardLibraryScanner.permissionToRequest()] == true) {
            rescanSdCardLibrary()
        } else {
            val root = view ?: return@registerForActivityResult
            Snackbar.make(root, R.string.sd_card_permission_denied, Snackbar.LENGTH_LONG)
                .setAction(R.string.sd_card_open_settings) {
                    SdCardLibraryScanner.openAppSettings(it.context)
                }
                .show()
        }
    }

    private fun rescanSdCardLibrary() {
        viewLifecycleOwner.lifecycleScope.launch {
            val before = withContext(Dispatchers.IO) { sdCardLibraryDao.count() }
            val total = sdCardLibraryScanner.rescan(requireContext())
            // Lists drawn before the scan finished don't know the new music: make them reload.
            if (total > 0 && total != before) {
                withContext(Dispatchers.IO) {
                    UltrasonicBus.publishActiveServerChanged(activeServerProvider.getActiveServer())
                }
            }
        }
    }

    override fun onCreateView(
        inflater: LayoutInflater,
        container: ViewGroup?,
        savedInstanceState: Bundle?
    ): View = inflater.inflate(R.layout.primary, container, false)

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        view.findViewById<View>(R.id.shuffle_all).setOnClickListener {
            radioStarter.shuffleAll(this)
        }
        val rows = view.findViewById<LinearLayout>(R.id.library_rows)
        view.findViewById<View>(R.id.library_edit).setOnClickListener {
            LibraryEditDialog.show(requireContext()) {
                showRows(rows, activeServerProvider.getActiveServer())
            }
        }
        val shelves = LibraryShelves(
            view.findViewById(R.id.library_shelves),
            musicServiceFactory,
            activeServerProvider,
            imageLoaderProvider
        ) { album ->
            findNavController().navigate(
                NavigationGraphDirections.toTrackCollection(
                    album.id,
                    isAlbum = true,
                    name = album.title,
                    parentId = album.parent
                )
            )
        }
        // Some rows depend on the server, so the rows follow server switches and offline mode.
        showRows(rows, activeServerProvider.getActiveServer())
        viewLifecycleOwner.lifecycleScope.launch {
            shelves.load()
            UltrasonicBus.activeServerChanged.collect { server ->
                showRows(rows, server)
                shelves.load()
            }
        }
        scanSdCardIfEnabled()
    }

    /** Rows for what this server lacks (the drawer used to hide the same items). */
    private fun hiddenRows(server: ServerSetting): Set<LibraryTab> = buildSet {
        if (server.podcastSupport == false) add(LibraryTab.PODCASTS)
        if (server.chatSupport == false) add(LibraryTab.CHAT)
        if (server.bookmarkSupport == false) add(LibraryTab.BOOKMARKS)
        if (server.shareSupport == false) add(LibraryTab.SHARES)
        if (server.videoSupport == false) add(LibraryTab.VIDEOS)
        if (activeServerProvider.isOffline()) add(LibraryTab.DOWNLOADS)
    }

    private fun showRows(rows: LinearLayout, server: ServerSetting) {
        // The first child holds the Edit and Shuffle all buttons.
        rows.removeViews(1, rows.childCount - 1)
        val inflater = LayoutInflater.from(rows.context)
        LibraryTab.arranged(LibraryLayout.order, LibraryLayout.hidden, hiddenRows(server))
            .forEach { tab ->
                val row = inflater.inflate(R.layout.library_row, rows, false) as TextView
                row.setText(tab.title)
                row.setCompoundDrawablesRelativeWithIntrinsicBounds(tab.icon, 0, 0, 0)
                row.setOnClickListener { open(tab) }
                rows.addView(row)
            }
    }

    private fun open(tab: LibraryTab) {
        val title = getString(tab.title)
        when (tab) {
            LibraryTab.ALBUMS -> openAlbums(
                title,
                Settings.lastAlbumSortOrder.takeIf { it.isNotEmpty() } ?: SortOrder.BY_NAME.name
            )

            LibraryTab.NEWEST -> openAlbums(title, SortOrder.NEWEST.name)

            LibraryTab.RECENT -> openAlbums(title, SortOrder.RECENT.name)

            else -> findNavController().navigate(directionsFor(tab, title))
        }
    }

    /** Where a row goes; the album rows are handled in [open]. */
    private fun directionsFor(tab: LibraryTab, title: String): NavDirections = when (tab) {
        LibraryTab.ARTISTS -> NavigationGraphDirections.toArtistList(title = title)

        LibraryTab.STARRED -> NavigationGraphDirections.toTrackCollection(getStarred = true)

        LibraryTab.RANDOM -> NavigationGraphDirections.toTrackCollection(getRandom = true)

        LibraryTab.GENRES -> NavigationGraphDirections.toGenreList()

        LibraryTab.FOLDERS -> NavigationGraphDirections.toMediaLibrary()

        LibraryTab.BOOKMARKS -> NavigationGraphDirections.toBookmarks()

        LibraryTab.VIDEOS -> NavigationGraphDirections.toTrackCollection(getVideos = true)

        LibraryTab.PODCASTS -> ActionOnlyNavDirections(R.id.podcastFragment)

        LibraryTab.DOWNLOADS -> ActionOnlyNavDirections(R.id.downloadsFragment)

        LibraryTab.SHARES -> ActionOnlyNavDirections(R.id.sharesFragment)

        LibraryTab.CHAT -> ActionOnlyNavDirections(R.id.chatFragment)

        LibraryTab.ALBUMS, LibraryTab.NEWEST, LibraryTab.RECENT ->
            error("Album rows open through openAlbums")
    }

    private fun openAlbums(title: String, order: String) {
        val args = NavigationGraphDirections.toAlbumList(
            AlbumListType.NEWEST,
            title = title,
            size = Settings.maxAlbums
        ).arguments
        args.putString(AlbumListFragment.ARG_ORDER_TYPE, order)
        findNavController().navigate(R.id.albumListFragment, args)
    }

    private fun scanSdCardIfEnabled() {
        if (!Settings.scanSdCardEnabled || !sdCardLibraryScanner.hasSdCard(requireContext())) return
        if (SdCardLibraryScanner.hasPermission(requireContext())) {
            rescanSdCardLibrary()
        } else if (!Settings.sdCardPermissionAsked) {
            Settings.sdCardPermissionAsked = true
            requestSdCardPermission.launch(SdCardLibraryScanner.permissionsToRequest())
        }
    }
}

interface FilterableFragment {
    fun setLayoutType(newType: LayoutType) {}
    fun setOrderType(newOrder: SortOrder)
    fun getOrderType(): SortOrder? = null
    var viewCapabilities: ViewCapabilities
}
