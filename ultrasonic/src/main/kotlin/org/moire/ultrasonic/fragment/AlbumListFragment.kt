/*
 * AlbumListFragment.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import androidx.core.view.MenuHost
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LiveData
import androidx.lifecycle.lifecycleScope
import androidx.navigation.fragment.findNavController
import androidx.navigation.fragment.navArgs
import androidx.recyclerview.widget.GridLayoutManager
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.AlbumGridDelegate
import org.moire.ultrasonic.adapters.AlbumRowDelegate
import org.moire.ultrasonic.adapters.ArtistAboutBinder
import org.moire.ultrasonic.adapters.DividerBinder
import org.moire.ultrasonic.adapters.HeaderViewBinder
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.adapters.PopupMenuFactory
import org.moire.ultrasonic.adapters.TrackViewBinder
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.model.AlbumListModel
import org.moire.ultrasonic.model.ArtistAboutModel
import org.moire.ultrasonic.model.GenrePicker
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.util.LayoutType
import org.moire.ultrasonic.util.LibraryLayout
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.ViewSettings
import org.moire.ultrasonic.view.FilterButtonBar
import org.moire.ultrasonic.view.SortOrder
import org.moire.ultrasonic.view.ViewCapabilities

/**
 * Displays a list of Albums from the media library
 *
 * Initial layout and sort order are passed through the fragment's arguments, never through
 * constructor parameters: OS-driven recreation instantiates fragments with the default
 * constructor, and only arguments survive that.
 */
class AlbumListFragment :
    EntryListFragment<Album>(),
    FilterableFragment {

    private var layoutType: LayoutType = LayoutType.LIST
    private var orderType: SortOrder? = null

    private val popupMenuFactory: PopupMenuFactory by inject()

    private val playbackQueue: PlaybackQueueActions by inject()
    private val playback: PlaybackRepository by inject()
    private val downloadManager: DownloadManager by inject()

    private var pageTop: PageTop? = null

    override val defaultObserver: (List<Album>) -> Unit = {
        if (navArgs.byArtist) showArtist() else super.defaultObserver(it)
    }

    /**
     * The ViewModel to use to get the data
     */
    override val listModel: AlbumListModel by viewModel()
    private val aboutModel: ArtistAboutModel by viewModel()

    /**
     * The id of the main layout
     */
    override val mainLayout: Int = R.layout.list_layout_generic

    /**
     * Whether to refresh the data onViewCreated
     */
    override val refreshOnCreation: Boolean = false

    private val navArgs: AlbumListFragmentArgs by navArgs()

    private var selectedGenre: String? = null

    /**
     * The central function to pass a query to the model and return a LiveData object
     */
    override fun getLiveData(refresh: Boolean, append: Boolean): LiveData<List<Album>> {
        fetchAlbums(refresh)

        return listModel.list
    }

    private fun fetchAlbums(
        refresh: Boolean = navArgs.refresh,
        append: Boolean = navArgs.append,
        newSortOrderChosen: Boolean = false
    ) {
        // All branching and coroutine handling lives in the model; the fragment only
        // forwards its state.
        listModel.fetchAlbums(
            byArtist = navArgs.byArtist,
            artistId = navArgs.id,
            artistName = navArgs.title,
            orderType = orderType,
            fallbackListType = navArgs.type,
            size = navArgs.size,
            offset = navArgs.offset,
            refresh = refresh,
            append = append,
            selectedGenre = selectedGenre,
            newSortOrderChosen = newSortOrderChosen
        )
    }

    override fun setLayoutType(newType: LayoutType) {
        layoutType = newType
        if (inLibrary) {
            LibraryLayout.albumLook = newType
        } else {
            Settings.lastViewType = newType.value
        }
        viewManager = if (layoutType == LayoutType.LIST) {
            LinearLayoutManager(this.context)
        } else {
            GridLayoutManager(
                this.context,
                ViewSettings.albumColumns(resources.configuration)
            ).also(::fillWidth)
        }

        listView!!.layoutManager = viewManager
        // An artist's page has all of it already.
        if (navArgs.byArtist) return
        listView!!.sidePadding(if (layoutType == LayoutType.COVER) GRID_EDGE_DP else 0)

        // Attach our onScrollListener
        val scrollListener = object : EndlessScrollListener(viewManager, ALBUM_VISIBLE_THRESHOLD) {
            override fun onLoadMore(page: Int, totalItemsCount: Int, view: RecyclerView?) {
                // Triggered only when new data needs to be appended to the list
                // Add whatever code is needed to append new items to the bottom of the list
                fetchAlbums(append = true)
            }
        }

        listView!!.addOnScrollListener(scrollListener)
    }

    override fun setOrderType(newOrder: SortOrder) {
        orderType = newOrder

        // Persist to the arguments as well: instance state alone is lost on process death,
        // and Settings is only written for the main Albums tab.
        arguments?.putString(ARG_ORDER_TYPE, newOrder.name)

        // Only persist the sort order for the main Albums tab (not artist-specific views)
        if (!navArgs.byArtist) {
            Settings.lastAlbumSortOrder = newOrder.name
        }

        // If we are on an Artist page we just need to reorder the list. Otherwise refetch
        if (navArgs.byArtist) {
            listModel.sortListByOrder(newOrder)
        } else {
            fetchAlbums(refresh = true, append = false, newSortOrderChosen = true)
        }
    }

    // Falls back to the argument: the tab bar asks before onCreate has run on a lazily created tab.
    override fun getOrderType(): SortOrder? =
        orderType ?: arguments?.getString(ARG_ORDER_TYPE)?.let { SortOrder.fromName(it) }

    override var viewCapabilities: ViewCapabilities = ViewCapabilities(
        supportsGrid = true,
        supportedSortOrders = getListOfSortOrders()
    )

    @Suppress("ComplexMethod")
    private fun getListOfSortOrders(): List<SortOrder> {
        val useId3 = Settings.id3TagsEnabled
        val isOnline = !activeServerProvider.isOffline()

        val supported = mutableListOf<SortOrder>()

        if (isOnline || useId3) {
            supported.add(SortOrder.NEWEST)
        }
        if (isOnline) {
            supported.add(SortOrder.RECENT)
        }
        if (isOnline) {
            supported.add(SortOrder.FREQUENT)
        }
        if (isOnline && !useId3) {
            supported.add(SortOrder.HIGHEST)
        }
        if (isOnline || useId3) {
            supported.add(SortOrder.RANDOM)
        }
        if (isOnline) {
            supported.add(SortOrder.STARRED)
        }
        if (isOnline || useId3) {
            supported.add(SortOrder.BY_NAME)
        }
        if (isOnline || useId3) {
            supported.add(SortOrder.BY_ARTIST)
        }
        if (isOnline || useId3) {
            supported.add(SortOrder.BY_GENRE)
        }

        return supported
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        // Initial state comes from the arguments (written by the creator of the fragment
        // and preserved by the OS across recreation), then the instance state wins if present.
        arguments?.let { args ->
            args.getString(ARG_LAYOUT_TYPE)?.let { layoutType = LayoutType.valueOf(it) }
            args.getString(ARG_ORDER_TYPE)?.let { orderType = SortOrder.fromName(it) }
        }
        savedInstanceState?.let { state ->
            state.getString(ARG_ORDER_TYPE)?.let { orderType = SortOrder.fromName(it) }
            selectedGenre = state.getString(ARG_SELECTED_GENRE)
        }
    }

    override fun onCreateView(
        inflater: LayoutInflater,
        container: ViewGroup?,
        savedInstanceState: Bundle?
    ): View? {
        // Every album list now opens as its own screen, so each one carries its sort bar;
        // on an artist's page it is part of the header, and in the Library it is in the toolbar.
        val layout = if (navArgs.byArtist || inLibrary) {
            mainLayout
        } else {
            R.layout.list_layout_filterable
        }
        return inflater.inflate(layout, container, false)
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)

        setupGenrePicker()

        // Setup refresh handler
        swipeRefresh = view.findViewById(refreshListId)
        swipeRefresh?.setOnRefreshListener {
            fetchAlbums(refresh = true)
        }

        // Load last layout from settings
        layoutType =
            if (inLibrary) LibraryLayout.albumLook else LayoutType.from(Settings.lastViewType)
        if (navArgs.byArtist) {
            setTitle("")
        } else if (inLibrary) {
            (requireActivity() as MenuHost).addMenuProvider(
                AlbumSortMenu(::getOrderType, viewCapabilities, {
                    layoutType
                }, ::sortBy, ::lookLike),
                viewLifecycleOwner,
                Lifecycle.State.RESUMED
            )
        } else {
            setTitle(navArgs.title)
            setupFilterBar(view.findViewById(R.id.filter_button_bar))
        }

        // Get a reference to the listView
        listView = view.findViewById(recyclerViewId)

        setLayoutType(layoutType)

        // Magic to switch between different view layouts:
        // We register two delegates, one which layouts grid items and one which layouts row items
        // Based on the current status of the ViewType, the right delegate is picked.
        viewAdapter.register(Album::class).to(
            AlbumRowDelegate(
                ::onItemClick,
                ::onContextMenuItemSelected,
                imageLoaderProvider = imageLoaderProvider,
                popupMenuFactory = popupMenuFactory
            ),
            AlbumGridDelegate(
                ::onItemClick,
                ::onContextMenuItemSelected,
                imageLoaderProvider,
                popupMenuFactory
            )
        ).withKotlinClassLinker { _, _ ->
            when (layoutType) {
                LayoutType.COVER -> AlbumGridDelegate::class
                LayoutType.LIST -> AlbumRowDelegate::class
            }
        }

        emptyTextView.setText(R.string.select_album_empty)
        if (navArgs.byArtist) setupArtistPage()
    }

    /** An artist's page: picture, Play and Shuffle, then their albums and their songs. */
    private fun setupArtistPage() {
        val list = listView ?: return
        pageTop = PageTop(this, list, imageLoaderProvider)
        viewAdapter.register(
            HeaderViewBinder(imageLoaderProvider, ::playArtist, setupSort = ::setupFilterBar)
        )
        viewAdapter.register(DividerBinder())
        viewAdapter.register(
            ArtistAboutBinder(aboutModel::turnOn, aboutModel::load) {
                findNavController().navigate(ArtistListFragment.pageOf(it))
            }
        )
        aboutModel.about.observe(viewLifecycleOwner) { showArtist() }
        // Last: it is registered for everything that has no binder of its own.
        viewAdapter.register(
            TrackViewBinder(
                onItemClick = { track, _ -> playSongs(from = track) },
                onContextMenuClick = { menuItem, track ->
                    contextMenuUtil.handleContextMenuTracks(menuItem, listOf(track), this)
                },
                checkable = false,
                draggable = false,
                lifecycleOwner = viewLifecycleOwner,
                popupMenuFactory = popupMenuFactory,
                playback = playback,
                activeServerProvider = activeServerProvider,
                downloadManager = downloadManager
            )
        )
        listModel.artistSongs.observe(viewLifecycleOwner) { showArtist() }
        listModel.artistCover.observe(viewLifecycleOwner) { showArtist() }
    }

    private fun showArtist() {
        val albums = listModel.list.value ?: return
        val songs = listModel.artistSongs.value.orEmpty()
        emptyView.isVisible = albums.isEmpty() && songs.isEmpty()
        if (emptyView.isVisible) {
            setTitle(navArgs.title)
            viewAdapter.submitList(emptyList())
            return
        }
        val counts = listOfNotNull(
            resources.getQuantityString(R.plurals.n_albums, albums.size, albums.size),
            songs.size.takeIf { it > 0 }
                ?.let { resources.getQuantityString(R.plurals.n_songs, it, it) }
        )
        val header = PageHeader(
            title = navArgs.title,
            details = counts.joinToString(PageHeader.SEPARATOR),
            entry = albums.firstOrNull(),
            artistCover = listModel.artistCover.value?.takeIf { it.isNotEmpty() },
            round = true,
            sortable = albums.size > 1
        )
        pageTop?.show(header)
        aboutModel.show(navArgs.title, albums.mapNotNull { it.title })
        val songRows = if (songs.isEmpty()) {
            emptyList()
        } else {
            listOf(DividerBinder.Divider(R.string.search_songs)) + songs
        }
        viewAdapter.submitList(
            listOf<Identifiable>(header) + albums + listOfNotNull(aboutModel.about.value) + songRows
        )
    }

    private fun playArtist(shuffle: Boolean) = contextMenuUtil.playTracksAndToast(
        fragment = this,
        insertionMode = QueueInsertionMode.CLEAR,
        // Until the songs are here, the player collects them by the artist's id.
        tracks = listModel.artistSongs.value.orEmpty(),
        id = navArgs.id,
        name = navArgs.title,
        shuffle = shuffle,
        isArtist = true
    )

    private fun playSongs(from: Track) {
        val songs = listModel.artistSongs.value.orEmpty()
        viewLifecycleOwner.lifecycleScope.launch {
            playbackQueue.add(
                tracks = songs,
                autoPlay = true,
                shuffle = false,
                insertionMode = QueueInsertionMode.CLEAR,
                startIndex = songs.indexOfFirst { it.id == from.id }.coerceAtLeast(0)
            )
        }
    }

    // Only an album takes one column of the grid; the header and the songs fill the width.
    private fun fillWidth(grid: GridLayoutManager) {
        grid.spanSizeLookup = object : GridLayoutManager.SpanSizeLookup() {
            override fun getSpanSize(position: Int): Int =
                if (viewAdapter.getCurrentList().getOrNull(position) is Album) 1 else grid.spanCount
        }
    }

    override fun onDestroyView() {
        pageTop = null
        super.onDestroyView()
    }

    /**
     * Genre picker: opened when the model asks for a genre while "By genre" is the active sort,
     * and handles its result.
     */
    private fun setupGenrePicker() {
        childFragmentManager.setFragmentResultListener(
            ItemSelectionDialogFragment.REQUEST_KEY,
            viewLifecycleOwner
        ) { _, bundle ->
            if (bundle.getBoolean(ItemSelectionDialogFragment.RESULT_CANCELLED)) {
                swipeRefresh?.isRefreshing = false
                // No genre chosen: leave "By genre" instead of keeping a blank list.
                if (selectedGenre == null && orderType == SortOrder.BY_GENRE) {
                    GenrePicker.fallbackOrder(viewCapabilities.supportedSortOrders)
                        ?.let { setOrderType(it) }
                }
                return@setFragmentResultListener
            }
            val genreName = bundle.getString(ItemSelectionDialogFragment.RESULT_SELECTED_ITEM)
            if (genreName != null) {
                selectedGenre = genreName
                fetchAlbums(refresh = true, append = false)
            }
        }
        listModel.genreSelectionRequest.observe(viewLifecycleOwner) { genres ->
            if (!GenrePicker.shouldShow(orderType, genres)) return@observe
            // One-shot: the next view rebuild must not deliver this request again.
            listModel.genreSelectionRequest.value = emptyList()
            if (childFragmentManager.findFragmentByTag(ItemSelectionDialogFragment.TAG) == null) {
                ItemSelectionDialogFragment.create(
                    R.string.main_genres_title,
                    genres.toTypedArray()
                ).show(childFragmentManager, ItemSelectionDialogFragment.TAG)
            }
        }
    }
    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putString(ARG_ORDER_TYPE, orderType?.name)
        outState.putString(ARG_SELECTED_GENRE, selectedGenre)
    }

    private fun sortBy(order: SortOrder) {
        setOrderType(order)
        requireActivity().invalidateMenu()
    }

    private fun lookLike(type: LayoutType) {
        setLayoutType(type)
        requireActivity().invalidateMenu()
    }

    override fun letterName(item: Identifiable): String? {
        val album = item as? Album
        return when (orderType) {
            SortOrder.BY_NAME -> album?.title
            SortOrder.BY_ARTIST -> album?.artist
            else -> null
        }
    }

    private fun setupFilterBar(bar: FilterButtonBar) {
        bar.setOnLayoutTypeChangedListener(::setLayoutType)
        bar.setOnOrderChangedListener(::setOrderType)
        // An artist's albums sort by name or year; the library lists offer every server order.
        val capabilities = if (navArgs.byArtist) {
            ViewCapabilities(
                supportsGrid = true,
                supportedSortOrders = listOf(
                    SortOrder.BY_NAME,
                    SortOrder.BY_YEAR
                )
            )
        } else {
            viewCapabilities
        }
        bar.configureWithCapabilities(capabilities, orderType)

        bar.setLayoutType(layoutType)
    }

    override fun onItemClick(item: Album) {
        val action = NavigationGraphDirections.toTrackCollection(
            id = item.id,
            isAlbum = item.isDirectory,
            name = item.title,
            parentId = item.parent
        )
        findNavController().navigate(action)
    }

    companion object {
        private const val ALBUM_VISIBLE_THRESHOLD = 20
        private const val GRID_EDGE_DP = 8

        /** Key for the initial [LayoutType], stored in the arguments by the creator. */
        const val ARG_LAYOUT_TYPE = "album_list_layout_type"

        /** Key for the sort order override, stored in the arguments and instance state. */
        const val ARG_ORDER_TYPE = "album_list_order_type"
        private const val ARG_SELECTED_GENRE = "album_list_selected_genre"
    }
}
