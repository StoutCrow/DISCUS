/*
 * PhoneContent.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.data

import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import timber.log.Timber

/** Artists, albums and playlists that are on this phone only. No server knows their ids. */
class PhoneContent(
    private val library: UnifiedLibraryRepository,
    private val files: LocalPlaylists,
    private val overlay: OverlayPlaylists
) {
    /** The songs in [id], or null when it is not one of the phone's own. Blocks. */
    fun tracks(id: String): List<Track>? = when {
        isOverlayPlaylistId(id) -> overlay.tracks(id)

        isLocalPlaylistId(id) -> files.tracks(id)

        else -> library.directory(id)?.let { content ->
            content.getTracks() + content.getAlbums().flatMap { album ->
                library.directory(album.id)?.getTracks().orEmpty()
            }
        }
    }

    /** Blocks. */
    fun playlists(): List<Playlist> = attempt { files.list() } + attempt { overlay.list() }

    @Suppress("TooGenericExceptionCaught") // a broken file must not hide the other lists
    private fun attempt(list: () -> List<Playlist>) = try {
        list()
    } catch (e: Exception) {
        Timber.w(e, "Could not list the phone's playlists")
        emptyList()
    }
}
