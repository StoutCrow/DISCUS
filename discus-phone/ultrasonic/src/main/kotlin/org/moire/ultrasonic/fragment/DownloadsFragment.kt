/*
 * DownloadsFragment.kt
 * Copyright (C) 2009-2021 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.MenuItem
import android.view.View
import androidx.core.view.isVisible
import androidx.lifecycle.LiveData
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.PopupMenuFactory
import org.moire.ultrasonic.adapters.SectionBinder
import org.moire.ultrasonic.adapters.TrackViewBinder
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.model.DownloadListModel
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.sync.SmartDownloads
import org.moire.ultrasonic.truck.TruckList
import org.moire.ultrasonic.util.ContextMenuUtil

/**
 * Shows what is downloading, what failed and what is saved on this phone. Downloads can be
 * stopped or tried again, one by one from the song's menu or all at once; saved songs play.
 */
class DownloadsFragment : MultiListFragment<Identifiable>() {

    private val playback: PlaybackRepository by inject()
    private val playbackQueue: PlaybackQueueActions by inject()
    private val downloadManager: DownloadManager by inject()
    private val popupMenuFactory: PopupMenuFactory by inject()
    private val contextMenuUtil: ContextMenuUtil by inject()
    private val smart: SmartDownloads by inject()
    private val truck: TruckList by inject()

    override val listModel: DownloadListModel by viewModel()

    override fun getLiveData(refresh: Boolean, append: Boolean): LiveData<List<Identifiable>> =
        listModel.page

    override fun setTitle(title: String?) = FragmentTitle.setTitle(this, R.string.menu_downloads)

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        setTitle(null)
        // The page follows the downloads by itself.
        swipeRefresh?.isEnabled = false
        emptyTextView.setText(R.string.downloads_empty)

        viewAdapter.register(SectionBinder(::onSectionAction))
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
                downloadManager = downloadManager,
                menuLayout = R.menu.context_menu_download,
                prepareMenu = { menu, track ->
                    val lists = downloadManager.observableDownloads.value
                    val failed = lists?.failed.orEmpty().any { it.id == track.id }
                    val pending = lists?.run { active + waiting }.orEmpty()
                        .any { it.id == track.id }
                    menu.findItem(R.id.downloads_menu_retry).isVisible = failed
                    menu.findItem(R.id.downloads_menu_stop).isVisible = pending || failed
                    menu.findItem(R.id.downloads_menu_delete).isVisible = !pending && !failed
                }
            )
        )
    }

    override val defaultObserver: (List<Identifiable>) -> Unit = {
        emptyView.isVisible = it.isEmpty()
        viewAdapter.submitList(it)
    }

    private fun onSectionAction(section: SectionBinder.Section) {
        when (section.title) {
            R.string.downloads_pending -> downloadManager.cancelAll()
            R.string.downloads_failed -> downloadManager.retryFailed()
            else -> play(listModel.saved.tracks, from = null)
        }
    }

    override fun onContextMenuItemSelected(menuItem: MenuItem, item: Identifiable): Boolean {
        val track = item as? Track ?: return false
        when (menuItem.itemId) {
            R.id.downloads_menu_retry -> downloadManager.retryFailed(track)

            R.id.downloads_menu_stop -> downloadManager.cancel(track)

            R.id.downloads_menu_delete -> {
                smart.onDeletedByHand(listOf(track))
                truck.onDeletedByHand(listOf(track))
                downloadManager.delete(listOf(track))
            }

            else -> return contextMenuUtil.handleContextMenuTracks(menuItem, listOf(track), this)
        }
        return true
    }

    override fun onItemClick(item: Identifiable) {
        val track = item as? Track ?: return
        val saved = listModel.saved.tracks
        play(if (saved.any { it.id == track.id }) saved else listOf(track), from = track)
    }

    /** Plays [tracks] from the song [from], or shuffled without one. */
    private fun play(tracks: List<Track>, from: Track?) {
        viewLifecycleOwner.lifecycleScope.launch {
            playbackQueue.add(
                tracks = tracks,
                autoPlay = true,
                shuffle = from == null,
                insertionMode = QueueInsertionMode.CLEAR,
                startIndex = tracks.indexOfFirst { it.id == from?.id }
            )
        }
    }
}
