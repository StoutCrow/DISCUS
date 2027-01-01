/*
 * TrackKeyResolver.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.TrackIdentityRow
import org.moire.ultrasonic.data.overlay.TrackLinkRow

/** Where a song was seen: a server (`serverId`, the server's song id) or an SD volume and file path. */
data class TrackSource(val kind: String, val sourceId: String, val trackId: String) {
    companion object {
        fun server(serverId: Int, songId: String) =
            TrackSource(TrackLinkRow.SERVER, serverId.toString(), songId)

        fun sd(volume: String, path: String) = TrackSource(TrackLinkRow.SD, volume, path)
    }
}

/**
 * Gives every song one [TrackKey]. A song is looked up by its link first (same source, same id),
 * then by MusicBrainz id, then by tags with the strong window. Only a new song gets a new key, and
 * a key never changes afterwards, so the duration bucket cannot split a song in two.
 */
class TrackKeyResolver(
    private val dao: OverlayDao,
    private val clock: () -> Long = System::currentTimeMillis
) {

    /** The key of [identity] seen at [source], created and linked if it is new. Null if it has no data at all. */
    @Synchronized
    fun resolve(identity: TrackIdentity, source: TrackSource): TrackKey? {
        dao.link(source.kind, source.sourceId, source.trackId)?.let { return TrackKey(it.trackKey) }
        val key = findExisting(identity) ?: create(identity) ?: return null
        dao.upsertLink(TrackLinkRow(source.kind, source.sourceId, source.trackId, key.value))
        identity.mbid?.trim()?.lowercase()?.takeIf {
            it.isNotEmpty()
        }?.let { dao.setMbid(key.value, it) }
        return key
    }

    private fun findExisting(identity: TrackIdentity): TrackKey? {
        val mbid = identity.mbid?.trim()?.lowercase()?.takeIf { it.isNotEmpty() }
        if (mbid != null) dao.identityByMbid(mbid)?.let { return TrackKey(it.trackKey) }
        val title = TrackText.titleOrAlbum(identity.title)
        if (title.isEmpty()) return null
        return dao.identitiesByTitle(title)
            .firstOrNull { row ->
                TrackMatcher.match(identity, row.toIdentity())?.isAutomatic == true
            }?.let { TrackKey(it.trackKey) }
    }

    private fun create(identity: TrackIdentity): TrackKey? {
        val key = TrackKeys.create(identity) ?: return null
        dao.insertIdentity(
            TrackIdentityRow(
                trackKey = key.value,
                mbid = identity.mbid?.trim()?.lowercase()?.takeIf { it.isNotEmpty() },
                artistN = TrackText.artist(identity.artist),
                albumN = TrackText.titleOrAlbum(identity.album),
                titleN = TrackText.titleOrAlbum(identity.title),
                durationSec = identity.durationSec,
                createdAt = clock()
            )
        )
        return key
    }

    private fun TrackIdentityRow.toIdentity() = TrackIdentity(
        artist = artistN,
        album = albumN,
        title = titleN,
        durationSec = durationSec,
        mbid = mbid
    )
}
