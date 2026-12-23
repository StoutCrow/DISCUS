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
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.widget.NestedScrollView
import androidx.lifecycle.lifecycleScope
import androidx.navigation.fragment.findNavController
import com.google.android.material.R as MaterialR
import com.google.android.material.card.MaterialCardView
import com.google.android.material.color.MaterialColors
import com.google.android.material.snackbar.Snackbar
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.koin.androidx.scope.ScopeFragment
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.LibraryTile
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.ServerSetting
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.Mix
import org.moire.ultrasonic.service.RadioStarter
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.LayoutType
import org.moire.ultrasonic.util.LibraryLayout
import org.moire.ultrasonic.util.SdCardLibraryScanner
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.UiModes
import org.moire.ultrasonic.view.SortOrder
import org.moire.ultrasonic.view.ViewCapabilities

/**
 * The library home: the main lists first, then the album shelves, then the other pages under
 * "More" (LibraryTab). Search lives in the bottom bar.
 */
class MainFragment : ScopeFragment() {

    private val sdCardLibraryScanner: SdCardLibraryScanner by inject()
    private val sdCardLibraryDao: SdCardLibraryDao by inject()
    private val activeServerProvider: ActiveServerProvider by inject()
    private val radioStarter: RadioStarter by inject()
    private val libraryAlbums: LibraryAlbums by inject()
    private val imageLoaderProvider: ImageLoaderProvider by inject()

    private var mainTiles: Map<LibraryTab, LibraryTile> = emptyMap()
    private var tileAlbums: List<Album> = emptyList()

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
        view.findViewById<View>(R.id.library_edit).setOnClickListener {
            LibraryEditDialog.show(requireContext()) {
                showRows(view, activeServerProvider.getActiveServer())
            }
        }
        val complex = UiModes.profile.animations
        val colour = PageColour(this, imageLoaderProvider)
        (view as NestedScrollView).setOnScrollChangeListener {
                _: View,
                _: Int,
                y: Int,
                _: Int,
                _: Int
            ->
            colour.backdrop?.moveUp(y)
        }
        val shelves = LibraryShelves(
            view.findViewById(R.id.library_shelves),
            view.findViewById<LinearLayout>(R.id.library_featured).takeIf { complex },
            libraryAlbums,
            imageLoaderProvider,
            onOpenAll = { title, order ->
                LibraryNavigation.openAlbums(findNavController(), getString(title), order.name)
            }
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
        shelves.onFront = colour::follow
        showMixes(view.findViewById(R.id.library_mixes))
        // Some rows depend on the server, so the rows follow server switches and offline mode.
        showRows(view, activeServerProvider.getActiveServer())
        viewLifecycleOwner.lifecycleScope.launch {
            shelves.load { if (complex) showTileCovers(it) }
            UltrasonicBus.activeServerChanged.collect { server ->
                showRows(view, server)
                shelves.load { if (complex) showTileCovers(it) }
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
    }

    private fun showRows(view: View, server: ServerSetting) {
        val lists = view.findViewById<LinearLayout>(R.id.library_rows)
        val more = view.findViewById<LinearLayout>(R.id.library_more_rows)
        val columns = LibraryTile.columns(resources)
        val (main, others) = LibraryTab
            .arranged(LibraryLayout.order, LibraryLayout.hidden, hiddenRows(server))
            .partition { it.main }
        mainTiles = main.associateWith { tabTile(lists, it) }
        LibraryTile.arrange(lists, mainTiles.values + shuffleTile(lists), columns)
        LibraryTile.arrange(more, others.map { tabTile(more, it) }, columns)
        showTileCovers(tileAlbums)
    }

    private fun tabTile(parent: ViewGroup, tab: LibraryTab) = LibraryTile.create(parent).apply {
        show(getString(tab.title), tab.icon)
        view.setOnClickListener { LibraryNavigation.open(findNavController(), it.context, tab) }
    }

    private fun showMixes(row: LinearLayout) {
        val tiles = Mix.entries.map { mix ->
            LibraryTile.create(row).apply {
                show(getString(mix.title), mix.icon)
                view.setOnClickListener {
                    val args = NavigationGraphDirections.toTrackCollection(mix = mix.name)
                    findNavController().navigate(args)
                }
            }
        }
        LibraryTile.arrange(row, tiles, LibraryTile.columns(resources))
    }

    /** The one tile that plays something, so the only one in the accent colour. */
    private fun shuffleTile(parent: ViewGroup) = LibraryTile.create(parent).apply {
        show(getString(R.string.shuffle_all), R.drawable.media_shuffle)
        (view as MaterialCardView).setCardBackgroundColor(
            MaterialColors.getColor(view, MaterialR.attr.colorPrimaryContainer)
        )
        view.setOnClickListener { radioStarter.shuffleAll(this@MainFragment) }
    }

    /** Covers for the tiles, from the far end of the shelf so that they don't repeat its start. */
    private fun showTileCovers(albums: List<Album>) {
        tileAlbums = albums
        val covers = albums.filter { !it.coverArt.isNullOrEmpty() }.distinctBy { it.coverArt }
            .reversed()
        val loader = imageLoaderProvider.getImageLoader()
        mainTiles.values.zip(covers).forEach { (tile, album) -> tile.showCover(loader, album) }
    }

    override fun onDestroyView() {
        mainTiles = emptyMap()
        super.onDestroyView()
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
