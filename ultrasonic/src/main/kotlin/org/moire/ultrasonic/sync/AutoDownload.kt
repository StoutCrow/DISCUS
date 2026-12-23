/*
 * AutoDownload.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import android.content.SharedPreferences
import androidx.core.content.edit
import org.moire.ultrasonic.data.MetaDatabase
import org.moire.ultrasonic.domain.Track

/** Which albums and playlists of a server the user keeps downloaded, and what the app pinned for it. */
class KeepList(private val prefs: () -> SharedPreferences) {
    fun albums(serverId: Int): Set<String> = set("syncKeepAlbums_$serverId")

    fun playlists(serverId: Int): Set<String> = set("syncKeepPlaylists_$serverId")

    fun isKept(serverId: Int, id: String, playlist: Boolean): Boolean =
        id in (if (playlist) playlists(serverId) else albums(serverId))

    fun setKept(serverId: Int, id: String, playlist: Boolean, keep: Boolean) {
        val key = if (playlist) "syncKeepPlaylists_$serverId" else "syncKeepAlbums_$serverId"
        val now = set(key).toMutableSet()
        if (keep) now += id else now -= id
        prefs().edit { putStringSet(key, now) }
    }

    /** Songs this feature pinned; only these are ever unpinned by it. */
    fun pinned(serverId: Int): Set<String> = set("syncAutoPinned_$serverId")

    fun setPinned(serverId: Int, ids: Set<String>) =
        prefs().edit { putStringSet("syncAutoPinned_$serverId", ids) }

    // A copy: the set returned by SharedPreferences must not be changed.
    private fun set(key: String): Set<String> = prefs().getStringSet(key, null)?.toSet().orEmpty()
}

/** What to pin, what to let go, and which songs count as pinned by the app from now on. */
data class DownloadPlan(val pin: List<Track>, val unpin: List<Track>, val claimed: Set<String>)

/**
 * Keeps the chosen albums, playlists and (optionally) the starred songs downloaded. The songs
 * come from the library mirror, so a changed album or playlist is followed on the next run.
 * Pure planning; the worker hands the plan to the DownloadManager.
 */
class AutoDownload(private val keep: KeepList, private val metaDb: (Int) -> MetaDatabase) {
    /** Songs that [isTheirs], pinned by the user before, are not claimed, so never let go here. */
    fun plan(
        serverId: Int,
        starred: List<Track>,
        isTheirs: (Track) -> Boolean = { false }
    ): DownloadPlan {
        val db = metaDb(serverId)
        val tracks = db.trackDao()
        val mirror = db.mirrorPlaylistDao()
        val wanted = LinkedHashMap<String, Track>()
        keep.albums(serverId).forEach { id -> tracks.byAlbum(id).forEach { wanted[it.id] = it } }
        keep.playlists(serverId).forEach { id ->
            val ids = mirror.trackIds(id)
            val rows = ids.chunked(CHUNK).flatMap { tracks.byIds(it) }.associateBy { it.id }
            ids.forEach { t -> rows[t]?.let { wanted[t] = it } }
        }
        starred.forEach { wanted.putIfAbsent(it.id, it) }
        val pinned = keep.pinned(serverId)
        val gone = pinned - wanted.keys
        val claimed = wanted.filter { (id, track) -> id in pinned || !isTheirs(track) }.keys
        val unpin = gone.toList().chunked(CHUNK).flatMap { tracks.byIds(it) }
        return DownloadPlan(wanted.values.toList(), unpin, claimed)
    }

    private companion object {
        const val CHUNK = 500
    }
}
