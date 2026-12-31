/*
 * OverlayPlaylists.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data

import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track

private const val OVERLAY_PLAYLIST_PREFIX = "discus-pl:"
private const val SQL_CHUNK = 400

/** True for the id of a playlist stored on this device in the overlay (imported or made here). */
fun isOverlayPlaylistId(id: String?): Boolean = id != null && id.startsWith(OVERLAY_PLAYLIST_PREFIX)

fun overlayPlaylistId(localId: Long): String = OVERLAY_PLAYLIST_PREFIX + localId

/** The row id inside [overlayPlaylistId], or null for any other id. */
fun overlayPlaylistLocalId(id: String?): Long? =
    if (isOverlayPlaylistId(id)) id!!.removePrefix(OVERLAY_PLAYLIST_PREFIX).toLongOrNull() else null

/**
 * Playlists kept in the overlay database: files imported from M3U/M3U8/PLS, and later lists made
 * on the device. Shown next to the server lists. Only songs that exist on the SD card can be
 * played from here; songs of a server stay in the list for linking and export. Blocking: call
 * off the main thread.
 */
class OverlayPlaylists(private val overlay: OverlayDao, private val sd: SdCardLibraryDao) {
    fun list(): List<Playlist> = overlay.playlists().map { row ->
        Playlist(
            id = overlayPlaylistId(row.id),
            name = row.name,
            comment = "Local",
            songCount = overlay.playlistItems(row.id).size.toString()
        )
    }.sortedBy { it.name.lowercase() }

    /** The playable tracks of one playlist, in list order. */
    fun tracks(id: String): List<Track> {
        val localId = overlayPlaylistLocalId(id) ?: return emptyList()
        val keys = overlay.playlistItems(localId).mapNotNull { it.trackKey }
        if (keys.isEmpty()) return emptyList()
        val pathOfKey = HashMap<String, String>()
        keys.distinct().chunked(SQL_CHUNK).forEach { chunk ->
            overlay.sdLinksOfKeys(chunk).forEach {
                pathOfKey.putIfAbsent(it.trackKey, it.sourceTrackId)
            }
        }
        val entries = HashMap<String, SdCardTrackEntry>()
        pathOfKey.values.distinct().chunked(SQL_CHUNK).forEach { chunk ->
            sd.tracksByPaths(chunk).forEach { entries[it.path] = it }
        }
        return keys.mapNotNull { key -> pathOfKey[key]?.let { entries[it] }?.toTrack() }
    }

    fun delete(id: String) {
        overlayPlaylistLocalId(id)?.let {
            overlay.clearPlaylistItems(it)
            overlay.deletePlaylist(it)
        }
    }
}
