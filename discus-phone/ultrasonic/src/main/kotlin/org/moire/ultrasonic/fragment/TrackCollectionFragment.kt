/*
 * TrackCollectionFragment.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.graphics.Canvas
import android.os.Bundle
import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import android.view.View
import androidx.core.view.MenuHost
import androidx.core.view.MenuProvider
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LiveData
import androidx.lifecycle.lifecycleScope
import androidx.navigation.fragment.findNavController
import androidx.navigation.fragment.navArgs
import androidx.recyclerview.widget.ItemTouchHelper
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.button.MaterialButton
import com.google.android.material.snackbar.Snackbar
import java.util.Collections
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.AlbumHeader
import org.moire.ultrasonic.adapters.AlbumRowDelegate
import org.moire.ultrasonic.adapters.DividerBinder
import org.moire.ultrasonic.adapters.HeaderViewBinder
import org.moire.ultrasonic.adapters.PopupMenuFactory
import org.moire.ultrasonic.adapters.SectionBinder
import org.moire.ultrasonic.adapters.SwipeQueueDecor
import org.moire.ultrasonic.adapters.TrackViewBinder
import org.moire.ultrasonic.adapters.TrackViewHolder
import org.moire.ultrasonic.adapters.aboveBottomBar
import org.moire.ultrasonic.adapters.starFromSwipe
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.albumOrder
import org.moire.ultrasonic.data.isLocalPlaylistId
import org.moire.ultrasonic.data.isOverlayPlaylistId
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.FragmentTitle.setTitle
import org.moire.ultrasonic.model.AlbumExtrasModel
import org.moire.ultrasonic.model.TrackCollectionModel
import org.moire.ultrasonic.service.AllSongs
import org.moire.ultrasonic.service.CachedMusicService
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.LastPlayed
import org.moire.ultrasonic.service.Mix
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.subsonic.ShareHandler
import org.moire.ultrasonic.subsonic.VideoPlayer
import org.moire.ultrasonic.sync.KeepList
import org.moire.ultrasonic.sync.PrefsMirrorProgress
import org.moire.ultrasonic.sync.SyncScheduler
import org.moire.ultrasonic.sync.SyncSettings
import org.moire.ultrasonic.util.ContextMenuUtil
import org.moire.ultrasonic.util.DownloadAction
import org.moire.ultrasonic.util.DownloadUtil
import org.moire.ultrasonic.util.EditionTags
import org.moire.ultrasonic.util.EntryByDiscAndTrackComparator
import org.moire.ultrasonic.util.GestureSettings
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.SwipeAction
import org.moire.ultrasonic.util.UiUtil.navigateToCurrent
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.util.confirmed
import org.moire.ultrasonic.util.toastingExceptionHandler
import org.moire.ultrasonic.view.SortOrder
import org.moire.ultrasonic.view.ViewCapabilities
import timber.log.Timber

/**
 * Displays a group of tracks, eg. the songs of an album, of a playlist etc.
 *
 * In most cases the data should be just a list of Entries, but there are some cases
 * where the list can contain Albums as well. This happens especially when having ID3 tags disabled,
 * or using Offline mode, both in which Indexes instead of Artists are being used.
 *
 * The initial sort order is passed through the fragment's arguments, never through a
 * constructor parameter: OS-driven recreation instantiates fragments with the default
 * constructor, and only arguments survive that.
 */
@Suppress("TooManyFunctions")
open class TrackCollectionFragment :
    MultiListFragment<MusicDirectory.Child>(),
    FilterableFragment {

    private var albumButtons: View? = null
    private var trackBinder: TrackViewBinder? = null
    private var selectButton: MaterialButton? = null
    internal var playNowButton: MaterialButton? = null
    private var playNextButton: MaterialButton? = null
    private var playLastButton: MaterialButton? = null
    private var pinButton: MaterialButton? = null
    private var unpinButton: MaterialButton? = null
    private var downloadButton: MaterialButton? = null
    private var deleteButton: MaterialButton? = null
    private var playAllButtonVisible = false
    private var shareButtonVisible = false
    private var playAllButton: MenuItem? = null
    private var shareButton: MenuItem? = null

    internal val playbackQueue: PlaybackQueueActions by inject()
    private val shareHandler: ShareHandler by inject()
    private val playback: PlaybackRepository by inject()
    private val downloadManager: DownloadManager by inject()
    private val popupMenuFactory: PopupMenuFactory by inject()
    internal val contextMenuUtil: ContextMenuUtil by inject()
    private val downloadUtil: DownloadUtil by inject()
    private val videoPlayer: VideoPlayer by inject()
    private val serviceFactory: MusicServiceFactory by inject()
    private val allSongs: AllSongs by inject()
    private val keepList: KeepList by inject()
    private val lastPlayed: LastPlayed by inject()

    override val listModel: TrackCollectionModel by viewModel()
    private val extrasModel: AlbumExtrasModel by viewModel()

    private var sortOrder: SortOrder? = null
    private var pageTop: PageTop? = null
    private var pageTitle: String? = null
    private var albumDiscs: AlbumDiscs? = null
    private var undoBar: Snackbar? = null

    /**
     * The id of the main layout
     */
    override val mainLayout: Int = R.layout.list_layout_track

    private val navArgs: TrackCollectionFragmentArgs by navArgs()

    override val refreshOnCreation: Boolean
        get() = (!navArgs.isAlbum || navArgs.autoPlay) && navArgs.mix == null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        // Initial state comes from the arguments (written by the creator of the fragment
        // and preserved by the OS across recreation), then the instance state wins if present.
        arguments?.getString(ARG_SORT_ORDER)?.let { sortOrder = SortOrder.fromName(it) }
        savedInstanceState?.getString(ARG_SORT_ORDER)?.let { sortOrder = SortOrder.fromName(it) }
    }

    @Suppress("LongMethod")
    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)

        albumButtons = view.findViewById(R.id.menu_album)

        // Setup refresh handler
        swipeRefresh = view.findViewById(refreshListId)
        swipeRefresh?.setOnRefreshListener {
            handleRefresh()
        }

        setupButtons(view)

        registerForContextMenu(listView!!)

        // Register our options menu
        (requireActivity() as MenuHost).addMenuProvider(
            menuProvider,
            viewLifecycleOwner,
            Lifecycle.State.RESUMED
        )

        // Create a View Manager
        viewManager = LinearLayoutManager(this.context)

        // Hook up the view with the manager and the adapter
        listView = view.findViewById<RecyclerView>(recyclerViewId).apply {
            setHasFixedSize(true)
            layoutManager = viewManager
            adapter = viewAdapter
        }

        viewAdapter.register(
            HeaderViewBinder(
                imageLoaderProvider = imageLoaderProvider,
                onPlay = { shuffle -> playAll(shuffle) },
                onSubtitle = ::artistLink
            )
        )
        pageTop = PageTop(this, listView!!, imageLoaderProvider)
        pageTitle?.let { setTitle(it) }

        val reorder = canReorder()
        val dragHelper = attachGestures(listView!!, reorder)

        // The checkbox column and the select bar only exist while selecting (see enterSelectMode).
        albumButtons?.isVisible = false

        val binder = TrackViewBinder(
            onItemClick = { file, _ -> onItemClick(file) },
            onContextMenuClick = { menu, id -> onContextMenuItemSelected(menu, id) },
            checkable = true,
            draggable = reorder,
            lifecycleOwner = viewLifecycleOwner,
            popupMenuFactory = popupMenuFactory,
            playback = playback,
            activeServerProvider = activeServerProvider,
            downloadManager = downloadManager,
            menuLayout = R.menu.context_menu_track_collection,
            prepareMenu = { menu, _ ->
                // Only server playlists can be edited; local M3U lists are read-only.
                val id = navArgs.playlistId
                menu.findItem(R.id.song_menu_remove_from_playlist)?.isVisible =
                    id != null && !isLocalPlaylistId(id) && !isOverlayPlaylistId(id) &&
                    !activeServerProvider.isOffline()
            },
            selectOnDemand = true,
            onSelectRequested = ::enterSelectMode,
            numbered = navArgs.isAlbum
        ).apply { startDrag = { holder -> dragHelper.startDrag(holder) } }
        trackBinder = binder
        viewAdapter.register(binder)

        viewAdapter.register(DividerBinder())
        viewAdapter.register(SectionBinder { listModel.made?.let { playFromHere(it.sideB) } })
        if (navArgs.isAlbum) albumDiscs = AlbumDiscs(this, extrasModel, viewAdapter)
        viewAdapter.register(
            AlbumRowDelegate(
                { entry -> onItemClick(entry) },
                { menuItem, entry -> onContextMenuItemSelected(menuItem, entry) },
                imageLoaderProvider = imageLoaderProvider,
                popupMenuFactory = popupMenuFactory
            )
        )

        observeDownloadStateForButtons()

        triggerButtonUpdate()

        // Update the buttons when the selection has changed
        viewAdapter.selectionRevision.observe(
            viewLifecycleOwner
        ) {
            triggerButtonUpdate()
            // Deselecting the last song ends select mode.
            if (trackBinder?.selectMode == true && viewAdapter.selectedSet.isEmpty()) {
                exitSelectMode()
            }
        }

        // Attach our onScrollListener
        val scrollListener = object : EndlessScrollListener(viewManager) {
            override fun onLoadMore(page: Int, totalItemsCount: Int, view: RecyclerView?) {
                Timber.w("LOAD MORE")
                // Triggered only when new data needs to be appended to the list
                // Add whatever code is needed to append new items to the bottom of the list
                loadMoreTracks()
            }
        }

        listView!!.addOnScrollListener(scrollListener)
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putString(ARG_SORT_ORDER, sortOrder?.name)
    }

    private fun loadMoreTracks() {
        if (displayRandom() || navArgs.getSongs || navArgs.genreName != null) {
            getLiveData(append = true)
        }
    }

    internal open fun handleRefresh() {
        getLiveData(refresh = true)
    }

    internal open fun setupButtons(view: View) {
        selectButton = view.findViewById(R.id.select_album_select)
        playNowButton = view.findViewById(R.id.select_album_play_now)
        playNextButton = view.findViewById(R.id.select_album_play_next)
        playLastButton = view.findViewById(R.id.select_album_play_last)
        pinButton = view.findViewById(R.id.select_album_pin)
        unpinButton = view.findViewById(R.id.select_album_unpin)
        downloadButton = view.findViewById(R.id.select_album_download)
        deleteButton = view.findViewById(R.id.select_album_delete)

        selectButton?.setOnClickListener {
            selectAllOrNone()
        }

        playNowButton?.setOnClickListener {
            playSelectedOrAllTracks(QueueInsertionMode.CLEAR)
        }

        playNextButton?.setOnClickListener {
            playSelectedOrAllTracks(QueueInsertionMode.AFTER_CURRENT)
        }

        playLastButton!!.setOnClickListener {
            playSelectedOrAllTracks(QueueInsertionMode.APPEND)
        }

        pinButton?.setOnClickListener {
            download(DownloadAction.PIN, getSelectedOrAllTracks())
        }

        downloadButton?.setOnClickListener {
            download(DownloadAction.DOWNLOAD, getSelectedOrAllTracks())
        }

        unpinButton?.setOnClickListener {
            requireContext().confirmed(
                R.string.common_unpin_selection_confirmation,
                R.string.common_unpin,
                { download(DownloadAction.UNPIN, getSelectedTracks()) }
            )
        }

        deleteButton?.setOnClickListener {
            requireContext().confirmed(
                R.string.common_delete_selection_confirmation,
                R.string.common_delete,
                { download(DownloadAction.DELETE, getSelectedTracks()) }
            )
        }
    }

    private val menuProvider: MenuProvider = object : MenuProvider {
        override fun onPrepareMenu(menu: Menu) {
            // Hide search button (from xml)
            menu.findItem(R.id.action_search).isVisible = false

            playAllButton = menu.findItem(R.id.select_album_play_all)

            if (playAllButton != null) {
                playAllButton!!.isVisible = playAllButtonVisible
            }

            shareButton = menu.findItem(R.id.menu_item_share)

            if (shareButton != null) {
                shareButton!!.isVisible = shareButtonVisible
            }

            menu.findItem(R.id.menu_item_keep_downloaded)?.let { item ->
                val target = keepTarget()
                item.isVisible = target != null
                item.isChecked = target != null &&
                    keepList.isKept(
                        activeServerProvider.getSelectedServerId(),
                        target.first,
                        target.second
                    )
            }
        }

        override fun onCreateMenu(menu: Menu, inflater: MenuInflater) {
            inflater.inflate(R.menu.track_collection_menu, menu)
        }

        override fun onMenuItemSelected(item: MenuItem): Boolean {
            if (item.itemId == R.id.select_album_play_all) {
                playAll()
                return true
            } else if (item.itemId == R.id.menu_item_share) {
                shareHandler.createShare(
                    fragment = this@TrackCollectionFragment,
                    tracks = getSelectedOrAllTracks(),
                    additionalId = navArgs.id
                )
                return true
            } else if (item.itemId == R.id.menu_item_keep_downloaded) {
                val (id, playlist) = keepTarget() ?: return true
                val keep = !item.isChecked
                item.isChecked = keep
                keepList.setKept(activeServerProvider.getSelectedServerId(), id, playlist, keep)
                SyncScheduler.scheduleAutoDownload(requireContext(), userStarted = false)
                this@TrackCollectionFragment.toast(
                    getString(if (keep) R.string.sync_keep_on else R.string.sync_keep_off)
                )
                return true
            }
            return false
        }
    }

    /** The album or server playlist shown, as (id, isPlaylist); null for other lists. */
    private fun keepTarget(): Pair<String, Boolean>? {
        if (activeServerProvider.isOffline()) return null
        val playlistId = navArgs.playlistId
        return when {
            playlistId != null && !isLocalPlaylistId(playlistId) &&
                !isOverlayPlaylistId(playlistId) -> playlistId to true

            navArgs.isAlbum && navArgs.id != null -> navArgs.id!! to false

            else -> null
        }
    }

    /** Server playlist songs can be dragged when edits go through the library mirror. */
    private fun canReorder(): Boolean {
        val target = keepTarget() ?: return false
        return target.second && SyncSettings.mirrorLibrary &&
            PrefsMirrorProgress { Settings.preferences }
                .get(activeServerProvider.getSelectedServerId()).mirrored
    }

    /**
     * Song rows: drag to reorder (server playlists only), swipe right to play next, swipe left
     * to add to the end of the queue. The row springs back; it is never removed.
     */
    @Suppress("LongMethod")
    private fun attachGestures(list: RecyclerView, reorder: Boolean): ItemTouchHelper {
        val decor = SwipeQueueDecor(list)

        val callback = object : ItemTouchHelper.SimpleCallback(
            ItemTouchHelper.UP or ItemTouchHelper.DOWN,
            ItemTouchHelper.LEFT or ItemTouchHelper.RIGHT
        ) {
            var start = -1
            var end = -1

            override fun getDragDirs(
                recyclerView: RecyclerView,
                viewHolder: RecyclerView.ViewHolder
            ): Int = if (reorder) super.getDragDirs(recyclerView, viewHolder) else 0

            override fun getSwipeDirs(
                recyclerView: RecyclerView,
                viewHolder: RecyclerView.ViewHolder
            ): Int {
                val track = (viewHolder as? TrackViewHolder)?.entry
                val swipeable = track != null && !track.isDirectory && !track.isVideo &&
                    trackBinder?.selectMode != true
                if (!swipeable) return 0
                var dirs = 0
                if (GestureSettings.songRight != SwipeAction.OFF) dirs = ItemTouchHelper.RIGHT
                if (GestureSettings.songLeft != SwipeAction.OFF) dirs = dirs or ItemTouchHelper.LEFT
                return dirs
            }

            override fun getSwipeThreshold(viewHolder: RecyclerView.ViewHolder): Float =
                SwipeQueueDecor.THRESHOLD

            override fun onChildDraw(
                c: Canvas,
                recyclerView: RecyclerView,
                viewHolder: RecyclerView.ViewHolder,
                dX: Float,
                dY: Float,
                actionState: Int,
                isCurrentlyActive: Boolean
            ) {
                if (actionState == ItemTouchHelper.ACTION_STATE_SWIPE && dX != 0f) {
                    decor.draw(c, viewHolder.itemView, dX, isCurrentlyActive)
                }
                super.onChildDraw(
                    c,
                    recyclerView,
                    viewHolder,
                    dX,
                    dY,
                    actionState,
                    isCurrentlyActive
                )
            }

            override fun onSwiped(viewHolder: RecyclerView.ViewHolder, direction: Int) {
                val position = viewHolder.bindingAdapterPosition
                val track = (viewHolder as? TrackViewHolder)?.entry
                val action = if (direction == ItemTouchHelper.RIGHT) {
                    GestureSettings.songRight
                } else {
                    GestureSettings.songLeft
                }
                // Before the redraw below, so the row shows the new star.
                if (track != null && action == SwipeAction.STAR) {
                    starFromSwipe(track, viewAdapter::notifyDataSetChanged)
                }
                // Spring the row back: it is only a gesture, nothing leaves the list.
                if (position != RecyclerView.NO_POSITION) viewAdapter.notifyItemChanged(position)
                if (track != null && action != SwipeAction.STAR) {
                    queueFromSwipe(
                        track,
                        next = action == SwipeAction.PLAY_NEXT,
                        playback,
                        playbackQueue
                    )
                }
            }

            override fun onMove(
                recyclerView: RecyclerView,
                viewHolder: RecyclerView.ViewHolder,
                target: RecyclerView.ViewHolder
            ): Boolean {
                val from = viewHolder.bindingAdapterPosition
                val to = target.bindingAdapterPosition
                val items = viewAdapter.getCurrentList().toMutableList()
                if (items.getOrNull(to) !is Track) return false
                // Moved by hand, synchronously: the async differ would move it too late.
                items.add(to, items.removeAt(from))
                viewAdapter.setList(items)
                viewAdapter.notifyItemMoved(from, to)
                if (start < 0) start = from
                end = to
                return true
            }

            override fun isLongPressDragEnabled(): Boolean = false

            override fun clearView(
                recyclerView: RecyclerView,
                viewHolder: RecyclerView.ViewHolder
            ) {
                super.clearView(recyclerView, viewHolder)
                decor.reset()
                if (start >= 0 && end >= 0 && start != end) commitMove(start, end)
                start = -1
                end = -1
            }
        }
        return ItemTouchHelper(callback).also { it.attachToRecyclerView(list) }
    }

    private fun commitMove(fromPosition: Int, toPosition: Int) {
        val playlistId = navArgs.playlistId ?: return
        // Adapter positions include the header row; the playlist counts songs only.
        val offset = viewAdapter.getCurrentList().indexOfFirst { it is Track }.coerceAtLeast(0)
        val from = fromPosition - offset
        val to = toPosition - offset
        viewLifecycleOwner.lifecycleScope.launch(toastingExceptionHandler()) {
            withContext(Dispatchers.IO) {
                (serviceFactory.getMusicService() as? CachedMusicService)
                    ?.movePlaylistSong(playlistId, from, to)
            }
        }
    }

    // Change the buttons if the status of any selected track changes
    private fun observeDownloadStateForButtons() {
        lifecycleScope.launch {
            UltrasonicBus.trackDownloadState.collect {
                if (it.progress != null) return@collect
                val selectedSongs = getSelectedTracks()
                if (!selectedSongs.any { song -> song.id == it.id }) return@collect
                triggerButtonUpdate(selectedSongs)
            }
        }
    }

    override fun onDestroyView() {
        undoBar?.dismiss()
        undoBar = null
        pageTop = null
        albumDiscs = null
        super.onDestroyView()
    }

    /**
     * Get the size of the underlying list
     */
    private val childCount: Int
        get() {
            val count = viewAdapter.getCurrentList().count()
            return if (listModel.showHeader) {
                count - 1
            } else {
                count
            }
        }

    private fun playAll(
        shuffle: Boolean = false,
        insertionMode: QueueInsertionMode = QueueInsertionMode.CLEAR
    ) {
        val hasSubFolders = viewAdapter.getCurrentList()
            .any { it is MusicDirectory.Child && it.isDirectory }

        val effectiveShuffle = if (Settings.artistIntent && navArgs.isAlbum) false else shuffle
        val isArtist = navArgs.isArtist

        // Need a valid id to recurse sub directories stuff
        if (hasSubFolders && navArgs.id != null) {
            contextMenuUtil.playTracksAndToast(
                fragment = this,
                insertionMode = insertionMode,
                id = navArgs.id!!,
                shuffle = effectiveShuffle,
                isArtist = isArtist
            )
        } else {
            viewLifecycleOwner.lifecycleScope.launch {
                if (!effectiveShuffle && insertionMode == QueueInsertionMode.CLEAR) {
                    listModel.made?.putIn(playback)
                }
                playbackQueue.add(
                    // The Songs list loads in pages; play all of them, not only those on screen.
                    tracks = if (navArgs.getSongs) {
                        withContext(Dispatchers.IO) { allSongs.load() }
                    } else {
                        getAllTracks()
                    },
                    insertionMode = insertionMode,
                    autoPlay = insertionMode != QueueInsertionMode.APPEND,
                    shuffle = effectiveShuffle
                )
                if (insertionMode == QueueInsertionMode.CLEAR) {
                    lastPlayed.add(navArgs, getAllTracks())
                    navigateToCurrent()
                }
            }
        }
    }

    private fun download(action: DownloadAction, tracks: List<Track>) =
        downloadUtil.justDownload(action = action, fragment = this, tracks = tracks)

    private fun playSelectedOrAllTracks(insertionMode: QueueInsertionMode) {
        contextMenuUtil.playTracksAndToast(
            fragment = this,
            insertionMode = insertionMode,
            tracks = getSelectedOrAllTracks()
        )
    }

    private fun selectAllOrNone() {
        val someUnselected = viewAdapter.selectedSet.size < childCount
        selectAll(someUnselected)
    }

    private fun selectAll(selected: Boolean) {
        var selectedCount = viewAdapter.selectedSet.size * -1

        selectedCount += viewAdapter.setSelectionStatusOfAll(selected)

        // Display toast: N tracks selected
        val selectedTrackCount = selectedCount.coerceAtLeast(0)
        toast(
            resources.getQuantityString(
                R.plurals.select_album_n_selected,
                selectedTrackCount,
                selectedTrackCount
            )
        )
    }

    @Synchronized
    fun triggerButtonUpdate(selection: List<Track> = getSelectedTracks()) {
        listModel.calculateButtonState(selection, ::updateButtonState)
    }

    private fun updateButtonState(show: TrackCollectionModel.Companion.ButtonStates) {
        // We are coming back from unknown context
        // and need to ensure Main Thread in order to manipulate the UI
        // If view is null, our view was disposed in the meantime
        if (view == null) return
        viewLifecycleOwner.lifecycleScope.launch(Dispatchers.Main) {
            val multipleSelection = viewAdapter.hasMultipleSelection()

            playNowButton?.isVisible = show.all
            playNextButton?.isVisible = show.all && multipleSelection
            playLastButton?.isVisible = show.all && multipleSelection
            pinButton?.isVisible = show.all && show.pin
            unpinButton?.isVisible = show.all && show.unpin
            downloadButton?.isVisible = show.all &&
                show.download &&
                !activeServerProvider.isOffline()
            deleteButton?.isVisible = show.all && show.delete
        }
    }

    override val defaultObserver: (List<MusicDirectory.Child>) -> Unit = {

        Timber.i("Received list")
        val entryList: MutableList<MusicDirectory.Child> = it.toMutableList()

        if (navArgs.isAlbum) {
            // An album shows its track numbers, so it is always in their order.
            entryList.sortWith(albumOrder)
            trackBinder?.numbered = SongText.hasOrder(entryList.filterIsInstance<Track>())
        } else if (listModel.currentListIsSortable && Settings.shouldSortByDisc) {
            Collections.sort(entryList, EntryByDiscAndTrackComparator())
        }

        val allVideos = entryList.all { entry -> entry.isVideo }
        val songCount = entryList.count { entry -> !entry.isDirectory }

        // Hide select button for video lists and singular selection lists
        selectButton!!.isVisible = !allVideos && viewAdapter.hasMultipleSelection() && songCount > 0

        // Show a text if we have no entries
        emptyView.isVisible = entryList.isEmpty()
        emptyTextView.setText(
            Mix.named(navArgs.mix)?.empty
                ?: LibraryTab.emptyText(displayStarred(), displayRandom())
        )

        triggerButtonUpdate()

        val isAlbumList = (navArgs.albumListType != null)

        val withHeader = songCount > 0 && listModel.showHeader && !allVideos
        // The header has its own Play button.
        playAllButtonVisible =
            !(isAlbumList || entryList.isEmpty()) && !allVideos && !withHeader
        shareButtonVisible = !activeServerProvider.isOffline() && songCount > 0

        playAllButton?.isVisible = playAllButtonVisible
        shareButton?.isVisible = shareButtonVisible

        if (withHeader) {
            val baseHeader = AlbumHeader(it, pageTitle ?: navArgs.name)
                .toPage(resources, navArgs.isAlbum)
            val intentBadges = if (navArgs.isAlbum && Settings.artistIntent) {
                EditionTags.badges(
                    EditionTags.detect(album = pageTitle ?: navArgs.name),
                    artistIntent = true,
                    includeOriginalFallback = true
                )
            } else {
                emptyList()
            }
            val header = if (intentBadges.isNotEmpty()) {
                baseHeader.copy(
                    details = SongText.line(
                        baseHeader.details,
                        intentBadges.joinToString(" · ")
                    )
                )
            } else {
                baseHeader
            }
            pageTop?.show(header)
            val page = listOf(header) + entryList
            listModel.made?.let { made -> viewAdapter.submitList(made.rows(header, resources)) }
                ?: albumDiscs?.show(navArgs.id, page) ?: viewAdapter.submitList(page)
        } else {
            viewAdapter.submitList(entryList)
        }

        val playAll = navArgs.autoPlay

        if (playAll && songCount > 0) {
            playAll(navArgs.shuffle, QueueInsertionMode.CLEAR)
        }

        listModel.currentListIsSortable = true

        Timber.i("Processed list")
    }

    internal fun getSelectedTracks(): List<Track> =
        viewAdapter.getCurrentList().filterIsInstance<Track>()
            .filter { viewAdapter.isSelected(it.longId) }

    private fun getAllTracks(): List<Track> =
        viewAdapter.getCurrentList().filterIsInstance<Track>().filter { !it.isDirectory }

    fun getSelectedOrAllTracks(): List<Track> = getSelectedTracks().ifEmpty {
        getAllTracks()
    }

    override fun setTitle(title: String?) {
        pageTitle = title
        setTitle(this@TrackCollectionFragment, title)
    }

    fun setTitle(id: Int) = setTitle(getString(id))

    /** Opens the artist of an album whose songs all name the same one. */
    private fun artistLink(): (() -> Unit)? {
        if (!navArgs.isAlbum || !activeServerProvider.shouldUseId3Tags()) return null
        val songs = getAllTracks()
        val id = songs.map { it.artistId }.distinct().singleOrNull() ?: return null
        return {
            findNavController().navigate(
                NavigationGraphDirections.toAlbumList(
                    type = AlbumListType.SORTED_BY_NAME,
                    byArtist = true,
                    id = id,
                    title = songs.first().artist,
                    size = 1000,
                    offset = 0
                )
            )
        }
    }

    @Suppress("LongMethod", "CyclomaticComplexMethod")
    override fun getLiveData(
        refresh: Boolean,
        append: Boolean
    ): LiveData<List<MusicDirectory.Child>> {
        Timber.i("Starting gathering track collection data...")
        val id = navArgs.id
        val isAlbum = navArgs.isAlbum
        val name = navArgs.name
        val playlistId = navArgs.playlistId
        val podcastChannelId = navArgs.podcastChannelId
        val playlistName = navArgs.playlistName
        val shareId = navArgs.shareId
        val shareName = navArgs.shareName
        val genreName = navArgs.genreName

        val getStarredTracks = displayStarred()
        val getVideos = navArgs.getVideos
        val getRandomTracks = displayRandom()
        val size = if (navArgs.size < 0) Settings.maxSongs else navArgs.size
        val offset = navArgs.offset
        val refresh2 = navArgs.refresh || refresh

        if (refresh || append || listModel.currentList.value == null) {
            // The whole branching and the coroutine itself live in the model; the fragment
            // only forwards its state and updates the title along the way.
            listModel.launchWithLoadingIndicator {
                val mix = Mix.named(navArgs.mix)
                if (mix != null) {
                    setTitle(mix.title)
                    // Pulled down: another one than today's.
                    listModel.getMix(mix, fresh = refresh)
                } else if (playlistId != null) {
                    setTitle(playlistName!!)
                    listModel.getPlaylist(playlistId, playlistName)
                } else if (podcastChannelId != null) {
                    setTitle(getString(R.string.podcasts_label))
                    listModel.getPodcastEpisodes(podcastChannelId)
                } else if (shareId != null) {
                    setTitle(shareName)
                    listModel.getShare(shareId)
                } else if (genreName != null) {
                    setTitle(genreName)
                    listModel.getSongsForGenre(genreName, size, offset, append)
                } else if (navArgs.getSongs) {
                    setTitle(R.string.main_songs_title)
                    listModel.getSongs(append)
                } else if (getStarredTracks) {
                    setTitle(getString(R.string.main_songs_starred))
                    listModel.getStarred()
                } else if (getVideos) {
                    setTitle(R.string.main_videos)
                    listModel.getVideos(refresh2)
                } else if (id == null || getRandomTracks) {
                    // There seems to be a bug in ViewPager when resuming the Activity that sub-fragments
                    // arguments are empty. If we have no id, just show some random tracks
                    setTitle(R.string.main_songs_random)
                    listModel.getRandom(size, append)
                } else {
                    setTitle(if (isAlbum) SongText.albumPage(resources, name) else name)

                    if (isAlbum && !refresh && !navArgs.autoPlay) {
                        listModel.getAlbumWithBackgroundRefresh(
                            id,
                            name,
                            activeServerProvider.shouldUseId3Tags()
                        )
                    } else if (isAlbum && activeServerProvider.shouldUseId3Tags()) {
                        listModel.getAlbum(refresh2, id, name)
                    } else {
                        listModel.getMusicDirectory(refresh2, id, name)
                    }
                }
            }
        }
        return listModel.currentList
    }

    private fun displayStarred() = (sortOrder == SortOrder.STARRED) || navArgs.getStarred

    private fun displayRandom() = (sortOrder == SortOrder.RANDOM) || navArgs.getRandom

    override fun onContextMenuItemSelected(
        menuItem: MenuItem,
        item: MusicDirectory.Child
    ): Boolean {
        if (menuItem.itemId == R.id.song_menu_play_from_here && item is Track) {
            return playFromHere(item)
        }
        if (menuItem.itemId == R.id.song_menu_remove_from_playlist && item is Track) {
            return removeFromPlaylist(item)
        }
        // Album and folder rows use the collection menu, whose ids the song handler ignores.
        if (item !is Track) {
            return contextMenuUtil.handleContextMenu(menuItem, item, false, this)
        }

        val tracks = getClickedSong(item)

        return contextMenuUtil.handleContextMenuTracks(
            menuItem = menuItem,
            tracks = tracks,
            fragment = this
        )
    }

    private fun removeFromPlaylist(track: Track): Boolean {
        val playlistId = navArgs.playlistId ?: return false
        val songs = viewAdapter.getCurrentList().filterIsInstance<Track>()
        // A song can be in the list twice: take out the one that was held.
        val index = songs.indexOfFirst { it === track }
            .takeIf { it >= 0 } ?: songs.indexOfFirst { it.id == track.id }
        if (index < 0) return false
        editPlaylist(playlistId, { it.removeSongFromPlaylist(playlistId, index) }) {
            undoBar = Snackbar
                .make(requireView(), R.string.playlist_removed_song, Snackbar.LENGTH_LONG)
                .aboveBottomBar(requireActivity())
                .setAction(R.string.swipe_undo) {
                    editPlaylist(playlistId, { it.createPlaylist(playlistId, null, songs) })
                }
                .also { it.show() }
        }
        return true
    }

    private fun editPlaylist(id: String, change: (MusicService) -> Unit, done: () -> Unit = {}) {
        viewLifecycleOwner.lifecycleScope.launch(toastingExceptionHandler()) {
            withContext(Dispatchers.IO) { change(serviceFactory.getMusicService()) }
            listModel.getPlaylist(id, navArgs.playlistName.orEmpty())
            done()
        }
    }

    private fun playFromHere(track: Track) =
        playFromHere(getAllTracks().indexOfFirst { it.id == track.id })

    private fun playFromHere(startIndex: Int): Boolean {
        if (startIndex < 0) return false
        val allTracks = getAllTracks()
        lastPlayed.add(navArgs, allTracks)
        viewLifecycleOwner.lifecycleScope.launch {
            listModel.made?.putIn(playback)
            playbackQueue.add(
                tracks = allTracks,
                autoPlay = true,
                shuffle = false,
                insertionMode = QueueInsertionMode.CLEAR,
                startIndex = startIndex
            )
        }
        return true
    }

    private fun getClickedSong(item: MusicDirectory.Child): List<Track> =
        viewAdapter.getCurrentList().filterIsInstance<Track>().filter {
            it.id == item.id
        }

    override fun onItemClick(item: MusicDirectory.Child) {
        when {
            item.isDirectory -> {
                val action = NavigationGraphDirections.toTrackCollection(
                    id = item.id,
                    isAlbum = true,
                    name = item.title,
                    parentId = item.parent
                )
                findNavController().navigate(action)
            }

            item is Track && item.isVideo -> {
                videoPlayer.playVideo(requireContext(), item)
            }

            // Outside select mode a tap plays the list from this song, like other music apps.
            item is Track && trackBinder?.selectMode != true -> playFromHere(item)

            else -> {
                triggerButtonUpdate()
            }
        }
    }

    private fun enterSelectMode(track: Track) {
        val binder = trackBinder ?: return
        binder.selectMode = true
        albumButtons?.isVisible = true
        viewAdapter.notifySelected(track.longId)
        viewAdapter.notifyItemRangeChanged(0, viewAdapter.itemCount)
    }

    private fun exitSelectMode() {
        val binder = trackBinder ?: return
        binder.selectMode = false
        viewAdapter.setSelectionStatusOfAll(false)
        albumButtons?.isVisible = false
        viewAdapter.notifyItemRangeChanged(0, viewAdapter.itemCount)
    }

    override fun setOrderType(newOrder: SortOrder) {
        sortOrder = newOrder

        // Persist to the arguments as well: instance state alone is lost on process death,
        // and Settings is only written for the main Songs tab.
        arguments?.putString(ARG_SORT_ORDER, newOrder.name)

        val isSongsTab = navArgs.playlistId == null &&
            navArgs.podcastChannelId == null &&
            navArgs.shareId == null
        if (isSongsTab) Settings.lastSongsSortOrder = newOrder.name
        getLiveData(refresh = true)
    }

    override fun getOrderType(): SortOrder? = sortOrder

    override var viewCapabilities: ViewCapabilities = ViewCapabilities(
        supportsGrid = false,
        supportedSortOrders = getListOfSortOrders()
    )

    private fun getListOfSortOrders(): List<SortOrder> {
        val isOnline = !activeServerProvider.isOffline()
        val supported = mutableListOf(SortOrder.RANDOM)

        if (isOnline) {
            supported.add(SortOrder.STARRED)
        }
        return supported
    }

    companion object {
        /** Key for the sort order override, stored in the arguments and instance state. */
        const val ARG_SORT_ORDER = "track_collection_sort_order"
    }
}
