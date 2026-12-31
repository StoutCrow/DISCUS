/*
 * ContextMenuUtil.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import android.view.MenuItem
import androidx.fragment.app.Fragment
import androidx.navigation.fragment.findNavController
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.domain.GenericEntry
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.MusicVideoSheet
import org.moire.ultrasonic.metadata.SongInfoDialog
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.service.SongMixer
import org.moire.ultrasonic.subsonic.ShareHandler
import org.moire.ultrasonic.util.UiUtil.navigateToCurrent

class ContextMenuUtil(
    private val playbackQueue: PlaybackQueueActions,
    private val shareHandler: ShareHandler,
    private val downloadUtil: DownloadUtil,
    private val mixer: SongMixer
) {

    /*
     * Callback for menu items of collections (albums, artists etc)
     */
    fun handleContextMenu(
        menuItem: MenuItem,
        item: Identifiable,
        isArtist: Boolean,
        fragment: Fragment
    ): Boolean {
        when (menuItem.itemId) {
            R.id.menu_play_now ->
                playTracksAndToast(
                    fragment = fragment,
                    insertionMode = QueueInsertionMode.CLEAR,
                    id = item.id,
                    isArtist = isArtist
                )

            R.id.menu_shuffle ->
                playTracksAndToast(
                    fragment = fragment,
                    insertionMode = QueueInsertionMode.CLEAR,
                    id = item.id,
                    shuffle = true,
                    isArtist = isArtist
                )

            R.id.menu_play_next ->
                playTracksAndToast(
                    fragment = fragment,
                    insertionMode = QueueInsertionMode.AFTER_CURRENT,
                    id = item.id,
                    isArtist = isArtist
                )

            R.id.menu_play_last ->
                playTracksAndToast(
                    fragment = fragment,
                    insertionMode = QueueInsertionMode.APPEND,
                    id = item.id,
                    isArtist = isArtist
                )

            R.id.menu_start_mix -> startMixOf(item, isArtist, fragment)

            R.id.menu_pin ->
                downloadUtil.justDownload(
                    action = DownloadAction.PIN,
                    fragment = fragment,
                    id = item.id,
                    isArtist = isArtist
                )

            R.id.menu_unpin ->
                downloadUtil.justDownload(
                    action = DownloadAction.UNPIN,
                    fragment = fragment,
                    id = item.id,
                    isArtist = isArtist
                )

            R.id.menu_download ->
                downloadUtil.justDownload(
                    action = DownloadAction.DOWNLOAD,
                    fragment = fragment,
                    id = item.id,
                    isArtist = isArtist
                )

            else -> return false
        }
        return true
    }

    fun handleContextMenuTracks(
        menuItem: MenuItem,
        tracks: List<Track>,
        fragment: Fragment
    ): Boolean {
        when (menuItem.itemId) {
            R.id.song_menu_play_now -> {
                playTracksAndToast(
                    fragment = fragment,
                    insertionMode = QueueInsertionMode.CLEAR,
                    tracks = tracks
                )
            }

            R.id.song_menu_play_next -> {
                playTracksAndToast(
                    fragment = fragment,
                    insertionMode = QueueInsertionMode.AFTER_CURRENT,
                    tracks = tracks
                )
            }

            R.id.song_menu_play_last -> {
                playTracksAndToast(
                    fragment = fragment,
                    insertionMode = QueueInsertionMode.APPEND,
                    tracks = tracks
                )
            }

            R.id.song_menu_start_mix ->
                startMix(fragment, tracks.firstOrNull()?.title, replayed = true) { tracks.take(1) }

            R.id.song_menu_pin -> {
                downloadUtil.justDownload(
                    action = DownloadAction.PIN,
                    fragment = fragment,
                    tracks = tracks
                )
            }

            R.id.song_menu_unpin -> {
                downloadUtil.justDownload(
                    action = DownloadAction.UNPIN,
                    fragment = fragment,
                    tracks = tracks
                )
            }

            R.id.song_menu_download -> {
                downloadUtil.justDownload(
                    action = DownloadAction.DOWNLOAD,
                    fragment = fragment,
                    tracks = tracks
                )
            }

            R.id.song_menu_share -> {
                shareHandler.createShare(
                    fragment = fragment,
                    tracks = tracks
                )
            }

            R.id.song_menu_show_album -> {
                tracks.firstOrNull()?.let { navigateToAlbum(fragment, it) }
            }

            R.id.song_menu_show_artist -> {
                tracks.firstOrNull()?.let { navigateToArtist(fragment, it) }
            }

            R.id.song_menu_info -> {
                tracks.firstOrNull()?.let { SongInfoDialog.show(fragment, it) }
            }

            R.id.song_menu_music_video -> {
                tracks.firstOrNull()?.let { MusicVideoSheet(fragment, it).show() }
            }

            else -> return false
        }
        return true
    }

    private fun startMixOf(item: Identifiable, isArtist: Boolean, fragment: Fragment) {
        val name = (item as? ArtistOrIndex)?.name ?: (item as? GenericEntry)?.name
        // An artist's own songs belong in the mix; an album is not to be played again.
        startMix(fragment, name, replayed = isArtist) {
            downloadUtil.getTracksFromServerAsync(isArtist, item.id, true, name, false)
        }
    }

    /** Plays songs like the [seeds]; says so when there are hardly any. */
    fun startMix(
        fragment: Fragment,
        name: String?,
        replayed: Boolean,
        seeds: suspend () -> List<Track>
    ) = fragment.launchWithToast {
        when (mixer.start(seeds(), replayed)) {
            SongMixer.Outcome.STARTED -> fragment.getString(R.string.mix_from, name.orEmpty())
            SongMixer.Outcome.FILLED -> fragment.getString(R.string.mix_filled, name.orEmpty())
            SongMixer.Outcome.EMPTY -> fragment.getString(R.string.radio_failed)
        }
    }

    /** True while the queue is a mix that can follow what the user likes. */
    val hasMix: Boolean get() = mixer.isMix

    fun adjustMix(fragment: Fragment, song: Track, more: Boolean) = fragment.launchWithToast {
        val changed = mixer.adjust(song, more)
        val text = if (more) R.string.mix_closer else R.string.mix_away
        fragment.getString(if (changed) text else R.string.mix_same, song.title.orEmpty())
    }

    fun playTracksAndToast(
        fragment: Fragment,
        insertionMode: QueueInsertionMode,
        tracks: List<Track> = emptyList(),
        id: String? = null,
        name: String? = "",
        isShare: Boolean = false,
        isDirectory: Boolean = true,
        shuffle: Boolean = false,
        isArtist: Boolean = false
    ) {
        fragment.launchWithToast {
            val list = tracks.ifEmpty {
                downloadUtil.getTracksFromServerAsync(
                    isArtist,
                    requireNotNull(id),
                    isDirectory,
                    name,
                    isShare
                )
            }
            playbackQueue.add(
                tracks = list,
                insertionMode = insertionMode,
                autoPlay = insertionMode == QueueInsertionMode.CLEAR,
                shuffle = shuffle
            )
            if (insertionMode == QueueInsertionMode.CLEAR) fragment.navigateToCurrent()
            val resource = when (insertionMode) {
                QueueInsertionMode.AFTER_CURRENT -> R.plurals.n_songs_added_after_current

                QueueInsertionMode.APPEND -> R.plurals.n_songs_added_to_end

                QueueInsertionMode.CLEAR -> if (Settings.shouldTransitionOnPlayback) {
                    return@launchWithToast null
                } else {
                    R.plurals.n_songs_added_play_now
                }
            }
            fragment.resources.getQuantityString(resource, list.size, list.size)
        }
    }

    private fun navigateToAlbum(fragment: Fragment, track: Track) {
        val albumId = if (Settings.id3TagsEnabled) track.albumId else track.parent
        if (albumId.isNullOrEmpty()) return
        fragment.findNavController().navigate(
            NavigationGraphDirections.toTrackCollection(
                id = albumId,
                isAlbum = true,
                name = track.album,
                parentId = track.parent
            )
        )
    }

    private fun navigateToArtist(fragment: Fragment, track: Track) {
        val artistId = track.artistId
        if (!Settings.id3TagsEnabled || artistId.isNullOrEmpty()) return
        fragment.findNavController().navigate(
            NavigationGraphDirections.toAlbumList(
                type = AlbumListType.SORTED_BY_NAME,
                byArtist = true,
                id = artistId,
                title = track.artist,
                size = ARTIST_ALBUMS_PAGE_SIZE,
                offset = 0
            )
        )
    }

    companion object {
        private const val ARTIST_ALBUMS_PAGE_SIZE = 1000
    }
}
