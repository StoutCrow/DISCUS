/*
 * SearchFragment.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.MenuItem
import android.view.View
import androidx.annotation.StringRes
import androidx.core.view.isVisible
import androidx.lifecycle.lifecycleScope
import androidx.navigation.fragment.findNavController
import androidx.navigation.fragment.navArgs
import androidx.recyclerview.widget.RecyclerView
import androidx.swiperefreshlayout.widget.SwipeRefreshLayout
import com.google.android.material.tabs.TabLayout
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.MainActivity
import org.moire.ultrasonic.adapters.AlbumRowDelegate
import org.moire.ultrasonic.adapters.ArtistRowBinder
import org.moire.ultrasonic.adapters.DividerBinder
import org.moire.ultrasonic.adapters.GenreTileBinder
import org.moire.ultrasonic.adapters.LibraryTile
import org.moire.ultrasonic.adapters.MoreButtonBinder
import org.moire.ultrasonic.adapters.MoreButtonBinder.MoreButton
import org.moire.ultrasonic.adapters.PopupMenuFactory
import org.moire.ultrasonic.adapters.RecentSearchBinder
import org.moire.ultrasonic.adapters.TileGrid
import org.moire.ultrasonic.adapters.TrackViewBinder
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Artist
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.domain.Genre
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Index
import org.moire.ultrasonic.domain.SearchResult
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.FragmentTitle.setTitle
import org.moire.ultrasonic.model.GenreListModel
import org.moire.ultrasonic.model.SearchListModel
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.subsonic.VideoPlayer
import org.moire.ultrasonic.util.ContextMenuUtil
import org.moire.ultrasonic.util.RecentSearches
import org.moire.ultrasonic.util.RefreshableFragment
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.UiModes
import org.moire.ultrasonic.util.UiUtil
import org.moire.ultrasonic.util.UiUtil.toast

/**
 * Initiates a search on the media library and displays the results. Before a search it offers the
 * recent ones and the genres.
 */
class SearchFragment :
    MultiListFragment<Identifiable>(),
    RefreshableFragment {
    private var searchResult: SearchResult? = null
    override var swipeRefresh: SwipeRefreshLayout? = null
    private val playback: PlaybackRepository by inject()
    private val downloadManager: DownloadManager by inject()
    private val popupMenuFactory: PopupMenuFactory by inject()
    private val contextMenuUtil: ContextMenuUtil by inject()
    private val videoPlayer: VideoPlayer by inject()
    private val navArgs by navArgs<SearchFragmentArgs>()
    override val listModel: SearchListModel by viewModel()
    override val mainLayout: Int = R.layout.list_layout_tabs
    private val genreModel: GenreListModel by viewModel()
    private val libraryAlbums: LibraryAlbums by inject()
    private var genres: List<Genre> = emptyList()
    private var tabs: TabLayout? = null
    private var kind = Kind.ALL

    private enum class Kind(@StringRes val title: Int) {
        ALL(R.string.search_all),
        SONGS(R.string.search_songs),
        ALBUMS(R.string.search_albums),
        ARTISTS(R.string.search_artists)
    }

    /** What the results on screen are for; empty before a search. */
    val shownQuery get() = listModel.query

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        setTitle(this, R.string.search_title)

        listModel.searchResult.observe(
            viewLifecycleOwner
        ) {
            searchResult = it
            if (it != null) {
                populateList(it)
            } else {
                showStart()
            }
        }

        setupTabs(view)

        registerForContextMenu(listView!!)

        // Register our data binders
        // IMPORTANT:
        // They need to be added in the order of most specific -> least specific.
        viewAdapter.register(
            ArtistRowBinder(
                onItemClick = ::onItemClick,
                onContextMenuClick = ::onContextMenuItemSelected,
                enableSections = false,
                imageLoaderProvider = imageLoaderProvider,
                activeServerProvider = activeServerProvider,
                popupMenuFactory = popupMenuFactory
            )
        )

        viewAdapter.register(
            AlbumRowDelegate(
                onItemClick = ::onItemClick,
                onContextMenuClick = ::onContextMenuItemSelected,
                imageLoaderProvider = imageLoaderProvider,
                popupMenuFactory = popupMenuFactory
            )
        )

        viewAdapter.register(
            TrackViewBinder(
                onItemClick = { file, _ -> onItemClick(file) },
                onContextMenuClick = ::onContextMenuItemSelected,
                checkable = false,
                draggable = false,
                lifecycleOwner = viewLifecycleOwner,
                popupMenuFactory = popupMenuFactory,
                playback = playback,
                activeServerProvider = activeServerProvider,
                downloadManager = downloadManager
            )
        )

        viewAdapter.register(
            DividerBinder()
        )

        viewAdapter.register(
            MoreButtonBinder()
        )

        setupStart()

        // If the fragment was started with a query (e.g. from voice search),
        // try to execute search right away
        if (navArgs.query != null) {
            RecentSearches.add(navArgs.query!!)
            return search(navArgs.query!!, navArgs.autoplay)
        }
    }

    /** The page before a search: rows for the recent ones, tiles for the genres. */
    private fun setupStart() {
        viewAdapter.register(
            RecentSearchBinder(
                onClick = { (activity as? MainActivity)?.search(it) },
                onRemove = {
                    RecentSearches.remove(it)
                    showStart()
                }
            )
        )
        val covers = UiModes.profile.animations
        viewAdapter.register(
            Genre::class.java,
            GenreTileBinder(
                viewLifecycleOwner.lifecycleScope,
                imageLoaderProvider,
                coverOf = { if (covers) libraryAlbums.coverOf(it.name) else null },
                onClick = ::onGenreSelected
            )
        )
        val columns = LibraryTile.columns(resources)
        val isTile = { position: Int -> viewAdapter.getCurrentList().getOrNull(position) is Genre }
        viewManager = TileGrid.manager(requireContext(), columns, isTile)
        listView?.layoutManager = viewManager
        listView?.addItemDecoration(TileGrid(columns, resources.displayMetrics.density))
        listView?.addOnScrollListener(object : RecyclerView.OnScrollListener() {
            override fun onScrollStateChanged(list: RecyclerView, state: Int) {
                // The keyboard makes room for what is being looked at.
                if (state == RecyclerView.SCROLL_STATE_DRAGGING) UiUtil.hideKeyboard(activity)
            }
        })
        genreModel.getItems(false).observe(viewLifecycleOwner) {
            genres = it
            showStart()
        }
        showStart()
    }

    private fun setupTabs(view: View) {
        // There is nothing to load again.
        swipeRefresh = view.findViewById<SwipeRefreshLayout>(R.id.swipe_refresh_view)
            .apply { isEnabled = false }
        tabs = view.findViewById<TabLayout>(R.id.list_tabs).apply {
            offer(Kind.entries.map { it.title }, kind.ordinal, onChoice = ::showKind)
        }
    }

    private fun showKind(place: Int) {
        kind = Kind.entries[place]
        searchResult?.let(::populateList)
        listView?.scrollToPosition(0)
    }

    private fun showStart() {
        if (listModel.query.isNotEmpty() || searchResult != null) return
        tabs?.isVisible = false
        val recent = RecentSearches.all.map(RecentSearchBinder::RecentSearch)
        val list = mutableListOf<Identifiable>()
        if (recent.isNotEmpty()) list.add(DividerBinder.Divider(R.string.search_recent))
        list.addAll(recent)
        if (genres.isNotEmpty()) list.add(DividerBinder.Divider(R.string.main_genres_title))
        list.addAll(genres)
        emptyView.isVisible = false
        viewAdapter.submitList(list)
    }

    private fun onGenreSelected(genre: Genre) {
        findNavController().navigate(
            NavigationGraphDirections.toTrackCollection(
                genreName = genre.name,
                size = Settings.maxSongs,
                offset = 0
            )
        )
    }

    override fun onDestroyView() {
        UiUtil.hideKeyboard(activity)
        tabs = null
        super.onDestroyView()
    }

    /** Called by the search field while typing; the model waits for a pause before searching. */
    fun searchAsYouType(query: String) = listModel.searchAsYouType(query)

    private fun search(query: String, autoplay: Boolean) {
        listModel.launchWithLoadingIndicator {
            val result = listModel.search(query)
            if (result != null && autoplay) {
                autoplay()
            }
        }
    }

    /** The first of each kind, or everything of the kind that was chosen in the tabs. */
    private fun populateList(result: SearchResult) {
        tabs?.isVisible = true
        val list = when (kind) {
            Kind.ALL -> firstOfEach(result)
            Kind.SONGS -> result.songs
            Kind.ALBUMS -> result.albums
            Kind.ARTISTS -> result.artists
        }
        emptyView.isVisible = list.isEmpty()
        viewAdapter.submitList(list)
    }

    private fun firstOfEach(all: SearchResult): List<Identifiable> = buildList {
        val first = listModel.trimResultLength(all)
        addPart(Kind.ARTISTS, first.artists, all.artists.size)
        addPart(Kind.ALBUMS, first.albums, all.albums.size)
        addPart(Kind.SONGS, first.songs, all.songs.size)
    }

    private fun MutableList<Identifiable>.addPart(of: Kind, first: List<Identifiable>, all: Int) {
        if (first.isEmpty()) return
        add(DividerBinder.Divider(of.title))
        addAll(first)
        if (all > first.size) {
            add(MoreButton(of.ordinal) { tabs?.run { selectTab(getTabAt(of.ordinal)) } })
        }
    }
    private fun onArtistSelected(item: ArtistOrIndex) {
        // Create action based on type
        val action = if (item is Index) {
            SearchFragmentDirections.searchToTrackCollection(
                id = item.id,
                name = item.name,
                parentId = item.id,
                isArtist = false
            )
        } else {
            SearchFragmentDirections.searchToAlbumsList(
                type = AlbumListType.SORTED_BY_NAME,
                byArtist = true,
                id = item.id,
                title = item.name,
                size = 1000,
                offset = 0
            )
        }

        // Lets go!
        findNavController().navigate(action)
    }

    private fun onAlbumSelected(album: Album, autoplay: Boolean) {
        val action = SearchFragmentDirections.searchToTrackCollection(
            id = album.id,
            name = album.title,
            autoPlay = autoplay,
            isAlbum = true
        )
        findNavController().navigate(action)
    }

    private fun onSongSelected(song: Track, append: Boolean) {
        listModel.playSong(song, append)
        toast(resources.getQuantityString(R.plurals.n_songs_added_to_end, 1, 1))
    }

    private fun onVideoSelected(track: Track) {
        videoPlayer.playVideo(requireContext(), track)
    }

    private fun autoplay() {
        if (searchResult!!.songs.isNotEmpty()) {
            onSongSelected(searchResult!!.songs[0], false)
        } else if (searchResult!!.albums.isNotEmpty()) {
            onAlbumSelected(searchResult!!.albums[0], true)
        }
    }

    override fun onItemClick(item: Identifiable) {
        RecentSearches.add(listModel.query)
        when (item) {
            is ArtistOrIndex -> {
                onArtistSelected(item)
            }

            is Track -> {
                if (item.isVideo) {
                    onVideoSelected(item)
                } else {
                    onSongSelected(item, true)
                }
            }

            is Album -> {
                onAlbumSelected(item, false)
            }
        }
    }

    @Suppress("LongMethod")
    override fun onContextMenuItemSelected(menuItem: MenuItem, item: Identifiable): Boolean {
        // Here the Item could be a track or an album or an artist
        if (item is Track) {
            return contextMenuUtil.handleContextMenuTracks(
                menuItem = menuItem,
                tracks = listOf(item),
                fragment = this
            )
        } else {
            return contextMenuUtil.handleContextMenu(
                menuItem = menuItem,
                item = item,
                isArtist = item is Artist,
                fragment = this
            )
        }
    }
}
