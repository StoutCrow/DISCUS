/*
 * HistoryFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.MenuItem
import android.view.View
import androidx.activity.result.contract.ActivityResultContracts
import androidx.documentfile.provider.DocumentFile
import androidx.fragment.app.Fragment
import androidx.lifecycle.LiveData
import androidx.lifecycle.lifecycleScope
import androidx.navigation.fragment.findNavController
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.tabs.TabLayout
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.PopupMenuFactory
import org.moire.ultrasonic.adapters.SectionBinder
import org.moire.ultrasonic.adapters.TopRowBinder
import org.moire.ultrasonic.adapters.TrackViewBinder
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.model.HistoryListModel
import org.moire.ultrasonic.model.HistoryPeriod
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.util.ContextMenuUtil

/** How much was listened to on this phone, what the most, and the songs played last. */
class HistoryFragment : MultiListFragment<Identifiable>() {

    private val playback: PlaybackRepository by inject()
    private val playbackQueue: PlaybackQueueActions by inject()
    private val downloadManager: DownloadManager by inject()
    private val popupMenuFactory: PopupMenuFactory by inject()
    private val contextMenuUtil: ContextMenuUtil by inject()

    override val listModel: HistoryListModel by viewModel()

    override fun getLiveData(refresh: Boolean, append: Boolean): LiveData<List<Identifiable>> =
        listModel.page

    override val mainLayout = R.layout.list_layout_tabs

    override fun setTitle(title: String?) = FragmentTitle.setTitle(this, R.string.history_title)

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        setTitle(null)
        val periods = HistoryPeriod.entries
        view.findViewById<TabLayout>(R.id.list_tabs).offer(
            periods.map { it.title },
            periods.indexOf(listModel.period.value),
            onChoice = {
                listModel.period.value = periods[it]
                listView?.scrollToPosition(0)
            }
        )
        // The page follows the history by itself.
        swipeRefresh?.isEnabled = false

        viewAdapter.register(SectionBinder(::onSectionAction))
        viewAdapter.register(TopRowBinder(imageLoaderProvider, ::onTopClick))
        viewAdapter.register(
            TrackViewBinder(
                onItemClick = { track, _ -> onItemClick(track) },
                onContextMenuClick = { menuItem, track ->
                    onContextMenuItemSelected(menuItem, track)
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
    }

    override val defaultObserver: (List<Identifiable>) -> Unit = { viewAdapter.submitList(it) }

    private fun onSectionAction(section: SectionBinder.Section) {
        when (section.action) {
            R.string.history_play -> play(listModel.topSongs, 0)
            R.string.year_open -> StatsFragment.openYear(this)
            R.string.history_clear -> askToClear()
            R.string.history_share -> askForFolder()
            R.string.history_sharing -> changeSharing()
        }
    }

    private val folderPicker =
        registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { tree ->
            if (tree != null) {
                requireContext().contentResolver
                    .takePersistableUriPermission(tree, SettingsFragment.RW_FLAG)
                listModel.share(tree.toString())
                if (DocumentFile.fromTreeUri(requireContext(), tree)?.name ==
                    HISTORY
                ) {
                    askForParent()
                }
            }
        }

    /** Android opens nothing beside the picked folder, but Discus Desktop puts more there. */
    private fun askForParent() {
        MaterialAlertDialogBuilder(requireContext())
            .setMessage(R.string.history_parent_folder)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.history_folder) { _, _ -> folderPicker.launch(null) }
            .show()
    }

    private fun askForFolder() {
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.history_devices)
            .setMessage(R.string.history_share_explained)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.history_folder) { _, _ -> folderPicker.launch(null) }
            .show()
    }

    private fun changeSharing() {
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.history_devices)
            .setMessage(R.string.history_stop_explained)
            .setNeutralButton(R.string.common_cancel, null)
            .setNegativeButton(R.string.history_stop) { _, _ -> listModel.share("") }
            .setPositiveButton(R.string.history_folder) { _, _ -> folderPicker.launch(null) }
            .show()
    }

    private fun askToClear() {
        MaterialAlertDialogBuilder(requireContext())
            .setMessage(
                if (listModel.isShared) {
                    R.string.history_clear_shared_question
                } else {
                    R.string.history_clear_question
                }
            )
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.history_clear) { _, _ -> listModel.clear() }
            .show()
    }

    private fun onTopClick(row: TopRowBinder.Row) {
        if (!row.artist) {
            val songs = listModel.topSongs
            return play(songs, songs.indexOfFirst { it.id == row.track.id })
        }
        openArtist(row.track.artistId, row.name)
    }

    override fun onContextMenuItemSelected(menuItem: MenuItem, item: Identifiable): Boolean {
        val track = item as? Track ?: return false
        return contextMenuUtil.handleContextMenuTracks(menuItem, listOf(track), this)
    }

    override fun onItemClick(item: Identifiable) {
        val songs = listModel.recent
        play(songs, songs.indexOfFirst { it.id == item.id })
    }

    private fun play(tracks: List<Track>, from: Int) = playbackQueue.playIn(this, tracks, from)

    private companion object {
        const val HISTORY = "history"
    }
}

private const val ALL_ALBUMS = 1000

/** The albums of an artist from the history; nothing for one who is only on another device. */
internal fun Fragment.openArtist(id: String?, name: String) {
    if (id == null) return
    findNavController().navigate(
        NavigationGraphDirections.toAlbumList(
            type = AlbumListType.SORTED_BY_NAME,
            byArtist = true,
            id = id,
            title = name,
            size = ALL_ALBUMS,
            offset = 0
        )
    )
}

/** Nothing happens for a song that can't be played here, such as one of another server. */
internal fun PlaybackQueueActions.playIn(page: Fragment, tracks: List<Track>, from: Int) {
    if (from !in tracks.indices) return
    page.viewLifecycleOwner.lifecycleScope.launch {
        add(
            tracks = tracks,
            autoPlay = true,
            insertionMode = QueueInsertionMode.CLEAR,
            startIndex = from
        )
    }
}
