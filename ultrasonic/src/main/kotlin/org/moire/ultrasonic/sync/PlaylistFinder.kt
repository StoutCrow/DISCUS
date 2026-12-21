/*
 * PlaylistFinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import org.moire.ultrasonic.domain.Playlist

/** Finds the playlist a server just created when its answer did not name it. Pure. */
object PlaylistFinder {
    /**
     * The playlist called [name] that is newest: by its created time (ISO text sorts by time),
     * then by id. Ids are compared as numbers when both are numeric (Subsonic) and as text
     * otherwise (Navidrome ids are not numbers). Returns null when none has that name.
     */
    fun newestNamed(playlists: List<Playlist>, name: String): Playlist? =
        playlists.filter { it.name == name }
            .maxWithOrNull(compareBy<Playlist> { it.created }.thenComparator(::compareIds))

    private fun compareIds(a: Playlist, b: Playlist): Int {
        val x = a.id.toLongOrNull()
        val y = b.id.toLongOrNull()
        return if (x != null && y != null) x.compareTo(y) else a.id.compareTo(b.id)
    }
}
