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
import androidx.core.view.doOnLayout
import androidx.core.widget.NestedScrollView
import androidx.lifecycle.lifecycleScope
import androidx.navigation.fragment.findNavController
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
import org.moire.ultrasonic.service.LastPlayed
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.Mix
import org.moire.ultrasonic.service.PlayedPage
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
 * Home: what was played last, ways to start music, the album shelves, then the pages under
 * "More" ([LibraryTab]). The main lists are in the [LibraryFragment].
 */
class MainFragment : ScopeFragment() {

    private val sdCardLibraryScanner: SdCardLibraryScanner by inject()
    private val sdCardLibraryDao: SdCardLibraryDao by inject()
    private val activeServerProvider: ActiveServerProvider by inject()
    private val radioStarter: RadioStarter by inject()
    private val libraryAlbums: LibraryAlbums by inject()
    private val lastPlayed: LastPlayed by inject()
    private val imageLoaderProvider: ImageLoaderProvider by inject()

    /** How far the page was scrolled, and how long it was. */
    private var place = 0
    private var length = 0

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
        view.findViewById<View>(R.id.home_shuffle)
            .setOnClickListener { radioStarter.shuffleAll(this) }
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
            libraryAlbums,
            imageLoaderProvider,
            onOpenAll = { title, order ->
                LibraryNavigation.openAlbums(findNavController(), getString(title), order.name)
            }
        ) { album ->
            openAlbum(album.id, album.title, album.parent)
        }
        showMixes(view.findViewById(R.id.home_mixes))
        val content = view.findViewById<View>(R.id.home_content)
        savedInstanceState?.let {
            place = it.getInt(PLACE)
            length = it.getInt(LENGTH)
        }
        // As long as before until the covers are back, so the page can open where it was left.
        content.minimumHeight = length
        view.doOnLayout { it.scrollTo(0, place) }
        // Some rows depend on the server, so the rows follow server switches and offline mode.
        showRows(view, activeServerProvider.getActiveServer())
        viewLifecycleOwner.lifecycleScope.launch {
            showPlayed(view.findViewById(R.id.home_played), colour)
            shelves.load()
            content.minimumHeight = 0
            UltrasonicBus.activeServerChanged.collect { server ->
                showRows(view, server)
                showPlayed(view.findViewById(R.id.home_played), colour)
                shelves.load()
            }
        }
        scanSdCardIfEnabled()
    }

    private fun keepPlace() {
        val page = view ?: return
        place = page.scrollY
        length = page.findViewById<View>(R.id.home_content).height
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        keepPlace()
        outState.putInt(PLACE, place)
        outState.putInt(LENGTH, length)
    }

    override fun onDestroyView() {
        keepPlace()
        super.onDestroyView()
    }

    private fun openAlbum(id: String, name: String?, parent: String?) = findNavController()
        .navigate(
            NavigationGraphDirections.toTrackCollection(
                id = id,
                isAlbum = true,
                name = name,
                parentId = parent
            )
        )

    /** Full rows of tiles for what was played last; the first one colours the page. */
    private suspend fun showPlayed(container: LinearLayout, colour: PageColour) {
        val columns = LibraryTile.columns(resources)
        val pages = lastPlayed.load(PLAYED).let { it.take(it.size - it.size % columns) }
        val loader = imageLoaderProvider.getImageLoader()
        val tiles = pages.map { page ->
            LibraryTile.create(container).apply {
                show(page.name)
                showCover(loader, page.cover)
                view.setOnClickListener { open(page) }
            }
        }
        LibraryTile.arrange(container, tiles, columns)
        if (UiModes.profile.animations) pages.firstOrNull()?.cover?.let(colour::follow)
    }

    private fun open(page: PlayedPage) {
        if (!page.isPlaylist) return openAlbum(page.id, page.name, null)
        findNavController().navigate(
            NavigationGraphDirections.toTrackCollection(
                id = page.id,
                playlistId = page.id,
                name = page.name,
                playlistName = page.name
            )
        )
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
        val more = view.findViewById<LinearLayout>(R.id.library_more_rows)
        val rows = LibraryTab
            .arranged(LibraryLayout.order, LibraryLayout.hidden, hiddenRows(server))
            .filter { it.place == LibraryTab.Place.MORE }
        LibraryTile.arrange(more, rows.map { tabTile(more, it) }, LibraryTile.columns(resources))
    }

    private fun tabTile(parent: ViewGroup, tab: LibraryTab) = LibraryTile.create(parent).apply {
        show(getString(tab.title), tab.icon)
        view.setOnClickListener { LibraryNavigation.open(findNavController(), tab) }
    }

    private fun showMixes(row: LinearLayout) = Mix.entries.forEach { mix ->
        val word = layoutInflater.inflate(R.layout.home_mix, row, false) as TextView
        word.setText(mix.title)
        word.setOnClickListener {
            val args = NavigationGraphDirections.toTrackCollection(mix = mix.name)
            findNavController().navigate(args)
        }
        row.addView(word)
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

    private companion object {
        const val PLACE = "place"
        const val LENGTH = "length"
        const val PLAYED = 6
    }
}

interface FilterableFragment {
    fun setLayoutType(newType: LayoutType) {}
    fun setOrderType(newOrder: SortOrder)
    fun getOrderType(): SortOrder? = null
    var viewCapabilities: ViewCapabilities
}
