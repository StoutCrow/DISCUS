/*
 * SongRefs.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.domain.Track

/** Builds the [SongRef] the sync code needs from a track as the screens know it. Pure. */
object SongRefs {
    private const val SD_VOLUME_PART = 1

    fun identityOf(track: Track) = TrackIdentity(
        artist = track.artist,
        album = track.album,
        title = track.title,
        durationSec = track.duration,
        mbid = track.musicBrainzId,
        path = track.path
    )

    /**
     * The song as a [SongRef]. A server song belongs to [Track.serverId]; when that is not set
     * (older rows) it falls back to [activeServerId]. Returns null when the song cannot be
     * located (an SD file without a path, or a server song with no known server).
     */
    fun of(track: Track, activeServerId: Int): SongRef? {
        val source = if (isSdTrackId(track.id)) {
            val volume = track.id.split(':').getOrNull(SD_VOLUME_PART)
            val path = track.path
            if (volume == null || path.isNullOrEmpty()) return null
            TrackSource.sd(volume, path)
        } else {
            val serverId = if (track.serverId > 0) track.serverId else activeServerId
            if (serverId < 0) return null
            TrackSource.server(serverId, track.id)
        }
        return SongRef(identityOf(track), source)
    }
}
