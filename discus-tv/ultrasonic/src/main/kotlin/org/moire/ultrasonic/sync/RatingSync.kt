/*
 * RatingSync.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.TrackLinkRow
import org.moire.ultrasonic.data.overlay.UserTrackState

/** How the app syncs with one server. [ratingSupport] null means "not known yet". */
data class ServerSyncConfig(
    val serverId: Int,
    val mode: SyncMode = SyncMode.OFF,
    val isMaster: Boolean = false,
    val ratingSupport: Boolean? = null
)

fun interface ServerConfigSource {
    fun config(serverId: Int): ServerSyncConfig
}

/** One song as the UI knows it. [source] says where this copy lives (server id and song id, or SD path). */
data class SongRef(val identity: TrackIdentity, val source: TrackSource)

/** What a rating or star action did. */
sealed interface SubmitResult {
    /** The overlay holds the new value; [queued] changes wait for their servers. */
    data class Saved(val key: TrackKey, val queued: Int) : SubmitResult

    /** The song has no tags, no id and no path to key on: the caller keeps its old behaviour. */
    data object NoKey : SubmitResult
}

/**
 * The one entry point for "I rated or starred this song". It writes the overlay first (so the
 * screen never waits for a network) and queues one change per server that should hear about it.
 * Blocking: call from a background dispatcher.
 */
class RatingSync(
    private val dao: OverlayDao,
    private val resolver: TrackKeyResolver,
    private val outbox: Outbox,
    private val configs: ServerConfigSource,
    private val clock: () -> Long = System::currentTimeMillis
) {
    /** [rating] 1..5, or null to clear. */
    @Synchronized
    fun setRating(song: SongRef, rating: Int?): SubmitResult {
        val key = resolver.resolve(song.identity, song.source) ?: return SubmitResult.NoKey
        val value = normalizeRating(rating)
        val old = dao.state(key.value) ?: UserTrackState(key.value)
        dao.upsertState(old.copy(rating = value, ratingAt = clock()))
        return SubmitResult.Saved(
            key,
            fanOut(key, song.source, OpKind.RATE, (value ?: 0).toString())
        )
    }

    @Synchronized
    fun setStarred(song: SongRef, starred: Boolean): SubmitResult {
        val key = resolver.resolve(song.identity, song.source) ?: return SubmitResult.NoKey
        val old = dao.state(key.value) ?: UserTrackState(key.value)
        dao.upsertState(old.copy(starred = starred, starredAt = clock()))
        return SubmitResult.Saved(
            key,
            fanOut(key, song.source, OpKind.STAR, if (starred) "1" else "0")
        )
    }

    /** What the screen should show for [song], or null when the overlay has not seen it. */
    fun stateOf(song: SongRef): UserTrackState? {
        val link =
            dao.link(song.source.kind, song.source.sourceId, song.source.trackId) ?: return null
        return dao.state(link.trackKey)
    }

    private fun fanOut(key: TrackKey, origin: TrackSource, kind: OpKind, payload: String): Int {
        var queued = 0
        @Suppress("LoopWithTooManyJumpStatements")
        for (link in dao.linksOf(key.value)) {
            if (link.sourceKind != TrackLinkRow.SERVER) continue
            val serverId = link.sourceId.toIntOrNull() ?: continue
            val config = configs.config(serverId)
            val isOrigin = link.sourceKind == origin.kind &&
                link.sourceId == origin.sourceId &&
                link.sourceTrackId == origin.trackId
            // The server the user rated on always hears it (unless it is read-only); the
            // others only when they mirror us.
            val allowed = if (isOrigin) config.mode != SyncMode.PULL_ONLY else config.mode.canPush
            val supported = kind != OpKind.RATE || config.ratingSupport != false
            if (!allowed || !supported) continue
            outbox.enqueue(NewOp(serverId, kind, key.value, link.sourceTrackId, payload))
            queued++
        }
        return queued
    }
}
