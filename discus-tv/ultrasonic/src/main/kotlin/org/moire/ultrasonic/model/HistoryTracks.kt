/*
 * HistoryTracks.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.HistoryFile
import org.moire.ultrasonic.service.toTrack

/** Finds the songs of the listening history on this phone and its server. Blocking. */
class HistoryTracks(
    private val servers: ActiveServerProvider,
    private val unifiedLibrary: UnifiedLibraryRepository,
    private val phoneCopies: PhoneCopies
) {
    /** The songs as they are now, with their stars. Those of another server can't be played. */
    fun of(plays: List<PlayRow>): List<Track> {
        val (others, own) = plays.partition { it.serverId == HistoryFile.OTHER_DEVICE }
        val copies = others.associateWith {
            phoneCopies.copy(PhoneCopies.keyOf(it.toTrack()))?.path
        }
        val (here, server) = (own + others).partition { isSdTrackId(it.trackId) }
        val onPhone = unifiedLibrary.sdTracksAt(
            here.mapNotNull { it.path } + copies.values.filterNotNull()
        ).associateBy { it.path }
        val known = servers.getActiveMetaDatabase().trackDao()
            .byIds(server.map { it.trackId }).associateBy { it.id }
        val selected = servers.getSelectedServerId()
        return plays.mapNotNull { play ->
            when {
                // An id is only sure to mean the same song when the name agrees.
                play.serverId == HistoryFile.OTHER_DEVICE ->
                    known[play.trackId]?.takeIf { sortKey(it.title) == sortKey(play.title) }
                        ?: copies[play]?.let(onPhone::get)

                isSdTrackId(play.trackId) -> onPhone[play.path]

                play.serverId == selected || servers.isOffline() -> known[play.trackId]
                    ?: play.toTrack()

                else -> null
            }
        }.distinctBy { it.id }
    }
}
