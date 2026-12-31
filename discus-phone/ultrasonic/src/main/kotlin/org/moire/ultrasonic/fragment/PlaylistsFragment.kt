/*
 * PlaylistsFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.LayoutInflater
import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import android.view.View
import android.view.ViewGroup
import android.widget.PopupMenu
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.view.MenuHost
import androidx.core.view.MenuProvider
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LiveData
import androidx.lifecycle.lifecycleScope
import androidx.navigation.fragment.findNavController
import androidx.navigation.fragment.navArgs
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.ActionSheet
import org.moire.ultrasonic.adapters.GenreLists
import org.moire.ultrasonic.adapters.GenreListsBinder
import org.moire.ultrasonic.adapters.PlaylistRowBinder
import org.moire.ultrasonic.adapters.SheetAction
import org.moire.ultrasonic.adapters.SheetContent
import org.moire.ultrasonic.data.LocalPlaylists
import org.moire.ultrasonic.data.OverlayPlaylists
import org.moire.ultrasonic.data.isLocalPlaylistId
import org.moire.ultrasonic.data.isOverlayPlaylistId
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.fragment.FragmentTitle.setTitle
import org.moire.ultrasonic.model.PlaylistListModel
import org.moire.ultrasonic.service.LastPlayed
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.PhoneMixtapes
import org.moire.ultrasonic.service.TapeBalancer
import org.moire.ultrasonic.util.ConfirmationDialog
import org.moire.ultrasonic.util.ContextMenuUtil
import org.moire.ultrasonic.util.DownloadAction
import org.moire.ultrasonic.util.DownloadUtil
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.util.toastingExceptionHandler

/**
 * Displays the playlists stored on the server
 */
class PlaylistsFragment : MultiListFragment<Playlist>() {

    private val downloadUtil: DownloadUtil by inject()
    private val contextMenuUtil: ContextMenuUtil by inject()
    private val lastPlayed: LastPlayed by inject()
    private val localPlaylists: LocalPlaylists by inject()
    private val overlayPlaylists: OverlayPlaylists by inject()

    /**
     * The ViewModel to use to get the data
     */
    override val listModel: PlaylistListModel by viewModel()

    /**
     * The list is cached locally, no need to refresh it on creation
     */
    override val refreshOnCreation = false

    /**
     * The central function to pass a query to the model and return a LiveData object
     */
    override fun getLiveData(refresh: Boolean, append: Boolean): LiveData<List<Playlist>> =
        listModel.getItems(refresh)

    // A song can be added to a playlist in the lists beside this one.
    override fun look() {
        listModel.getItems(false)
    }

    private val navArgs: PlaylistsFragmentArgs by navArgs()

    override val defaultObserver: (List<Playlist>) -> Unit = {
        val displayed = if (navArgs.genres) it.filter(GenreLists::isOne) else GenreLists.fold(it)
        showEmpty(displayed.isEmpty())
        viewAdapter.submitList(displayed)
    }

    private val transfer = PlaylistTransferController(this) { listModel.getItems(true) }

    // Registered as fields so they exist before the fragment starts.
    private val importLauncher = registerForActivityResult(ActivityResultContracts.OpenDocument()) {
        it?.let(transfer::import)
    }
    private val exportLauncher = registerForActivityResult(
        ActivityResultContracts.CreateDocument("audio/x-mpegurl")
    ) { it?.let(transfer::export) }

    private val overflowMenu = object : MenuProvider {
        override fun onCreateMenu(menu: Menu, menuInflater: MenuInflater) {
            menuInflater.inflate(R.menu.playlists_menu, menu)
            menu.findItem(R.id.playlist_new).isVisible = !activeServerProvider.isOffline()
        }

        override fun onMenuItemSelected(menuItem: MenuItem): Boolean {
            when (menuItem.itemId) {
                R.id.playlist_new -> createPlaylist()
                R.id.playlist_import -> importLauncher.launch(arrayOf("*/*"))
                R.id.playlist_mixtapes -> MixtapeSheet(this@PlaylistsFragment).show()
                R.id.playlist_auto_dj -> AutoDjSheet(this@PlaylistsFragment).show()
                else -> return false
            }
            return true
        }
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)

        (requireActivity() as MenuHost).addMenuProvider(
            overflowMenu,
            viewLifecycleOwner,
            Lifecycle.State.RESUMED
        )

        setTitle(
            this,
            if (navArgs.genres) R.string.playlist_genres else R.string.playlist_label
        )
        emptyTextView.setText(R.string.select_playlist_empty)

        viewAdapter.register(
            Playlist::class.java,
            PlaylistRowBinder(
                viewLifecycleOwner.lifecycleScope,
                imageLoaderProvider,
                nameOf = ::displayName,
                previewOf = listModel::preview,
                onClick = ::onItemClick,
                openMenu = ::openMenu
            )
        )
        viewAdapter.register(
            GenreListsBinder(
                viewLifecycleOwner.lifecycleScope,
                imageLoaderProvider,
                previewOf = listModel::preview
            ) {
                findNavController()
                    .navigate(
                        R.id.playlistsFragment,
                        PlaylistsFragmentArgs(genres = true).toBundle()
                    )
            }
        )
    }

    private fun isDeviceOrLocal(playlist: Playlist): Boolean =
        isLocalPlaylistId(playlist.id) || isOverlayPlaylistId(playlist.id)

    private fun displayName(playlist: Playlist): String = when {
        navArgs.genres -> GenreLists.genreOf(playlist)
        isDeviceOrLocal(playlist) -> getString(R.string.playlist_local_row, playlist.name)
        else -> playlist.name
    }

    private fun openMenu(row: View, playlist: Playlist) {
        // Local (M3U) lists are read-only: only play and shuffle.
        val menuLayout = if (isOverlayPlaylistId(playlist.id)) {
            R.menu.select_playlist_context_device
        } else if (activeServerProvider.isOffline() || isLocalPlaylistId(playlist.id)) {
            R.menu.select_playlist_context_offline
        } else {
            R.menu.select_playlist_context
        }
        val popup = PopupMenu(row.context, row).apply {
            menuInflater.inflate(menuLayout, menu)
        }
        val menuActions = (0 until popup.menu.size())
            .mapNotNull { popup.menu.getItem(it) }
            .filter { it.isVisible }
            .map { entry ->
                SheetAction(entry.title ?: "", playlistIcon(entry.itemId)) {
                    onContextMenuItemSelected(entry, playlist)
                }
            }
        val mixtapeAction = SheetAction("Turn into Mixtape", R.drawable.ic_sheet_mix) {
            turnIntoMixtape(playlist)
        }
        val primary = menuActions.take(PRIMARY_SHEET_ROWS - 1) + mixtapeAction
        val more = menuActions.drop(PRIMARY_SHEET_ROWS - 1)
        ActionSheet.show(
            row.context,
            SheetContent(
                title = displayName(playlist),
                subtitle = null,
                loadCover = {
                    imageLoaderProvider.getImageLoader()
                        .loadImage(it, listModel.coverOf(playlist), false, 0)
                },
                primary = primary,
                more = more
            )
        )
    }

    private fun playlistIcon(itemId: Int): Int? = when (itemId) {
        R.id.playlist_menu_play_now -> R.drawable.ic_sheet_play
        R.id.playlist_menu_play_shuffled -> R.drawable.ic_sheet_shuffle
        R.id.playlist_menu_start_mix -> R.drawable.ic_sheet_mix
        R.id.playlist_menu_download -> R.drawable.ic_menu_download
        R.id.playlist_menu_pin -> R.drawable.ic_menu_pin
        R.id.playlist_menu_unpin -> R.drawable.ic_menu_unpin
        else -> null
    }

    private fun turnIntoMixtape(playlist: Playlist) {
        val failure = toastingExceptionHandler(getString(R.string.playlist_empty))
        viewLifecycleOwner.lifecycleScope.launch(failure) {
            val tracks = withContext(Dispatchers.IO) {
                val raw = when {
                    isOverlayPlaylistId(playlist.id) -> overlayPlaylists.tracks(playlist.id)

                    isLocalPlaylistId(playlist.id) -> localPlaylists.tracks(playlist.id)

                    else -> musicServiceFactory.getMusicService()
                        .getPlaylist(playlist.id, playlist.name)
                        .getTracks()
                }
                raw.filter { !it.isVideo }
            }
            if (tracks.isEmpty()) {
                toast(R.string.playlist_empty)
                return@launch
            }
            val (made, overflow) = PhoneMixtapes().fromTracks(
                name = playlist.name,
                tracks = tracks,
                minutes = TapeBalancer.DEFAULT_TAPE_MINUTES
            )
            val summary = if (overflow.isEmpty()) {
                "Saved \"${made.name}\" mixtape (A:${made.sideA.size} B:${made.sideB.size})"
            } else {
                "Saved \"${made.name}\" mixtape (${overflow.size} tracks overflowed)"
            }
            toast(summary)
        }
    }

    override fun onItemClick(item: Playlist) {
        val action = NavigationGraphDirections.toTrackCollection(
            id = item.id,
            playlistId = item.id,
            name = item.name,
            playlistName = item.name
        )
        findNavController().navigate(action)
    }

    override fun onContextMenuItemSelected(menuItem: MenuItem, item: Playlist): Boolean {
        when (menuItem.itemId) {
            R.id.playlist_menu_pin,
            R.id.playlist_menu_unpin,
            R.id.playlist_menu_download -> {
                downloadPlaylist(menuItem.itemId, item)
            }

            R.id.playlist_menu_play_now,
            R.id.playlist_menu_play_shuffled -> {
                val action = NavigationGraphDirections.toTrackCollection(
                    playlistId = item.id,
                    playlistName = item.name,
                    autoPlay = true,
                    shuffle = menuItem.itemId == R.id.playlist_menu_play_shuffled
                )
                findNavController().navigate(action)
            }

            R.id.playlist_menu_start_mix ->
                contextMenuUtil.startMix(this, item.name, replayed = false) {
                    downloadUtil.getTracksFromServerAsync(false, item.id, false, item.name, false)
                }

            R.id.playlist_menu_delete -> {
                deletePlaylist(item)
            }

            R.id.playlist_menu_export -> {
                transfer.exportTarget = item
                exportLauncher.launch(transfer.exportFileName(item))
            }

            R.id.playlist_menu_link -> transfer.link(item)

            R.id.playlist_menu_undo_push -> transfer.undoLastPush(item)

            R.id.playlist_menu_delete_local -> confirmDeleteLocal(item)

            R.id.playlist_info -> {
                displayPlaylistInfo(item)
            }

            R.id.playlist_update_info -> {
                updatePlaylistInfo(item)
            }

            else -> return false
        }
        return true
    }

    private fun downloadPlaylist(actionId: Int, playlist: Playlist) {
        val action = when (actionId) {
            R.id.playlist_menu_pin -> DownloadAction.PIN
            R.id.playlist_menu_unpin -> DownloadAction.UNPIN
            else -> DownloadAction.DOWNLOAD
        }
        downloadUtil.justDownload(
            action = action,
            fragment = this,
            id = playlist.id,
            name = playlist.name,
            isShare = false,
            isDirectory = false
        )
    }

    private fun confirmDeleteLocal(playlist: Playlist) {
        ConfirmationDialog.Builder(requireContext()).setIcon(R.drawable.ic_baseline_warning)
            .setTitle(R.string.common_confirm)
            .setMessage(resources.getString(R.string.delete_playlist, playlist.name))
            .setPositiveButton(R.string.common_ok) { _, _ -> transfer.deleteLocal(playlist) }
            .setNegativeButton(R.string.common_cancel, null).show()
    }

    private fun deletePlaylist(playlist: Playlist) {
        ConfirmationDialog.Builder(requireContext()).setIcon(R.drawable.ic_baseline_warning)
            .setTitle(R.string.common_confirm).setMessage(
                resources.getString(R.string.delete_playlist, playlist.name)
            ).setPositiveButton(R.string.common_ok) { _, _ ->
                viewLifecycleOwner.lifecycleScope.launch(
                    toastingExceptionHandler(
                        resources.getString(
                            R.string.menu_deleted_playlist_error,
                            playlist.name
                        )
                    )
                ) {
                    withContext(Dispatchers.IO) {
                        val musicService = musicServiceFactory.getMusicService()
                        musicService.deletePlaylist(playlist.id)
                    }

                    listModel.onPlaylistDeleted(playlist)
                    lastPlayed.remove(playlist.id)
                    toast(resources.getString(R.string.menu_deleted_playlist, playlist.name))
                }
            }.setNegativeButton(R.string.common_cancel, null).show()
    }

    private fun displayPlaylistInfo(playlist: Playlist) {
        val seen = when (playlist.public) {
            true -> getString(R.string.playlist_info_public)
            false -> getString(R.string.playlist_info_private)
            null -> null
        }
        val songs = playlist.songCount.toIntOrNull()
            ?.let { resources.getQuantityString(R.plurals.n_songs, it, it) }
        val localNote = if (isLocalPlaylistId(playlist.id)) {
            getString(R.string.playlist_local_read_only)
        } else {
            null
        }
        val lines = listOfNotNull(
            localNote,
            playlist.comment.ifBlank { null },
            songs,
            playlist.owner.ifBlank { null }?.let { getString(R.string.playlist_info_owner, it) },
            playlist.created.substringBefore('T').ifBlank { null }
                ?.let { getString(R.string.playlist_info_created, it) },
            seen
        )
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(displayName(playlist))
            .setMessage(lines.joinToString("\n").ifEmpty { getString(R.string.playlist_empty) })
            .setPositiveButton(R.string.common_ok, null)
            .show()
    }

    private fun updatePlaylistInfo(playlist: Playlist) {
        if (isDeviceOrLocal(playlist)) {
            toast(R.string.playlist_local_read_only)
            return
        }
        PlaylistForm.edit(requireContext(), playlist) { entry ->
            edit(R.string.playlist_updated_info, R.string.playlist_updated_info_error, entry.name) {
                it.updatePlaylist(playlist.id, entry.name, entry.comment, entry.public)
            }
        }
    }

    private fun createPlaylist() = PlaylistForm.create(requireContext()) { name ->
        edit(R.string.playlist_created, R.string.playlist_create_error, name) {
            it.createPlaylist(null, name, emptyList())
        }
    }

    /** Runs [change] on the server, says how it went and shows the lists anew. */
    private fun edit(done: Int, failed: Int, name: String, change: (MusicService) -> Unit) {
        val failure = toastingExceptionHandler(getString(failed, name))
        viewLifecycleOwner.lifecycleScope.launch(failure) {
            withContext(Dispatchers.IO) { change(musicServiceFactory.getMusicService()) }
            listModel.getItems(true)
            toast(getString(done, name))
        }
    }

    private companion object {
        const val PRIMARY_SHEET_ROWS = 5
    }
}
