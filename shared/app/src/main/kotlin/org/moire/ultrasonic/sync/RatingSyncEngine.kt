/*
 * RatingSyncEngine.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.SyncLogRow
import org.moire.ultrasonic.data.overlay.SyncStateRow
import org.moire.ultrasonic.data.overlay.TrackLinkRow
import org.moire.ultrasonic.data.overlay.UserTrackState

/**
 * One song as a server reports it. A null [rating] means "no rating" only when [ratingReported]
 * is true; servers without rating support report none and are never written to.
 */
data class RemoteSong(
    val songId: String,
    val identity: TrackIdentity,
    val rating: Int? = null,
    val ratingReported: Boolean = false,
    val starred: Boolean? = null
)

/** What to do the first time a song is linked with a server (spec 2.4: never push by default). */
enum class FirstLinkChoice {
    /** Take the server's value where the device has none (default). */
    IMPORT_INTO_UNRATED,

    /** Also send device values the server lacks or differs on. */
    PUSH_DEVICE,

    /** Leave both alone. */
    SKIP
}

/** One line of a dry run. */
data class PlanItem(
    val key: TrackKey,
    val serverId: Int,
    val remoteSongId: String,
    val field: SyncField,
    val local: String?,
    val remote: String?,
    val decision: MergeDecision<String>
)

/** The "what would change" result: nothing has been written when you hold one of these. */
data class SyncPlan(val serverId: Int, val items: List<PlanItem>) {
    val pulls: Int get() = items.count { it.decision.action == MergeAction.PULL }
    val pushes: Int get() = items.count { it.decision.action == MergeAction.PUSH }
    val conflicts: Int get() = items.count { it.decision.conflict }
    val skipped: Int get() = items.count { it.decision.action == MergeAction.SKIP }
    val isEmpty: Boolean get() = pulls == 0 && pushes == 0
}

/** The result of applying a plan; [runId] is what [RatingSyncEngine.undo] takes. */
data class ApplyResult(val runId: Long, val pulled: Int, val queued: Int)

/**
 * Plans and applies the three-way sync of ratings and stars with one server, from a snapshot
 * of the server's values. [plan] writes nothing but identity and link rows (metadata).
 * Subsonic gives no timestamp for a rating, so "newer" is decided by the base: see [RatingMerge].
 */
class RatingSyncEngine(
    private val dao: OverlayDao,
    private val resolver: TrackKeyResolver,
    private val outbox: Outbox,
    private val configs: ServerConfigSource,
    private val clock: () -> Long = System::currentTimeMillis
) {
    fun plan(
        serverId: Int,
        remote: List<RemoteSong>,
        firstLink: FirstLinkChoice = FirstLinkChoice.IMPORT_INTO_UNRATED
    ): SyncPlan {
        val config = configs.config(serverId)
        if (config.mode == SyncMode.OFF) return SyncPlan(serverId, emptyList())
        val items = ArrayList<PlanItem>()
        for (song in remote) {
            val key =
                resolver.resolve(song.identity, TrackSource.server(serverId, song.songId))
                    ?: continue
            val local = dao.state(key.value) ?: UserTrackState(key.value)
            val base = dao.syncState(key.value, serverId)
            if (song.ratingReported && config.ratingSupport != false) {
                item(key, serverId, song, SyncField.RATING, base, config, firstLink, local, song)
                    ?.let { items += it }
            }
            if (song.starred != null) {
                item(key, serverId, song, SyncField.STAR, base, config, firstLink, local, song)
                    ?.let { items += it }
            }
        }
        return SyncPlan(serverId, items)
    }

    @Suppress("LongParameterList", "CyclomaticComplexMethod")
    private fun item(
        key: TrackKey,
        serverId: Int,
        song: RemoteSong,
        field: SyncField,
        base: SyncStateRow?,
        config: ServerSyncConfig,
        firstLink: FirstLinkChoice,
        local: UserTrackState,
        remote: RemoteSong
    ): PlanItem? {
        val isRating = field == SyncField.RATING
        val localText = if (isRating) {
            local.rating?.toString()
        } else if (local.starred) {
            "1"
        } else {
            null
        }
        val remoteText = if (isRating) {
            normalizeRating(remote.rating)?.toString()
        } else if (remote.starred ==
            true
        ) {
            "1"
        } else {
            null
        }
        val known = if (isRating) base?.ratingKnown == true else base?.starKnown == true
        val baseText = when {
            !known -> null
            isRating -> base?.lastRating?.toString()
            else -> if (base?.lastStarred == true) "1" else null
        }
        var decision = RatingMerge.decide(
            hasBase = known,
            base = baseText,
            local = localText,
            remote = remoteText,
            mode = config.mode,
            serverIsMaster = config.isMaster,
            importIntoUnrated = firstLink != FirstLinkChoice.SKIP
        )
        val pushOnFirstLink = firstLink == FirstLinkChoice.PUSH_DEVICE && config.mode.canPush
        val skippedFirstLink = decision.firstLink && decision.action == MergeAction.SKIP
        if (skippedFirstLink && pushOnFirstLink && localText != null) {
            decision = MergeDecision(MergeAction.PUSH, localText, firstLink = true)
        }
        // Agreeing sides with an up-to-date base need no line.
        val agreed = localText == remoteText && baseText == localText
        if (decision.action == MergeAction.NONE && agreed && known) {
            return null
        }
        return PlanItem(key, serverId, song.songId, field, localText, remoteText, decision)
    }

    /** Writes the plan: pulls go into the overlay, pushes are queued, bases and the log are updated. */
    @Synchronized
    fun apply(plan: SyncPlan): ApplyResult {
        val now = clock()
        val runId = now
        val log = ArrayList<SyncLogRow>()
        var pulled = 0
        var queued = 0
        for (item in plan.items) {
            val value = item.decision.value
            when (item.decision.action) {
                MergeAction.PULL -> {
                    writeOverlay(item.key, item.field, value, now)
                    recordBase(item, value, now)
                    log += SyncLogRow(
                        runId = runId, time = now, serverId = item.serverId,
                        trackKey = item.key.value,
                        field = item.field.name, oldValue = item.local, newValue = value,
                        source = "server:${item.serverId}", target = TARGET_OVERLAY
                    )
                    pulled++
                }

                MergeAction.PUSH -> {
                    enqueue(item, value)
                    log += SyncLogRow(
                        runId = runId, time = now, serverId = item.serverId,
                        trackKey = item.key.value,
                        field = item.field.name, oldValue = item.remote, newValue = value,
                        source = "device", target = TARGET_SERVER
                    )
                    queued++
                }

                MergeAction.NONE -> if (item.local == item.remote) recordBase(item, item.local, now)

                MergeAction.SKIP -> Unit
            }
        }
        if (log.isNotEmpty()) dao.insertLog(log)
        dao.deleteLogOlderThan(now - LOG_KEEP_MS)
        return ApplyResult(runId, pulled, queued)
    }

    /**
     * Puts back what [runId] changed: overlay values return to what they were and pushed
     * values are pushed back to what the server held. An undone import is picked up again by
     * the next run unless the server is set to Off or Push only.
     */
    @Synchronized
    @Suppress("NestedBlockDepth")
    fun undo(runId: Long): Int {
        val rows = dao.logOfRun(runId)
        val now = clock()
        for (row in rows) {
            val field = SyncField.valueOf(row.field)
            if (row.target == TARGET_OVERLAY) {
                writeOverlay(TrackKey(row.trackKey), field, row.oldValue, now)
                dao.syncState(row.trackKey, row.serverId)?.let { base ->
                    dao.upsertSyncState(rebased(base, field, row.oldValue, now))
                }
            } else {
                val link = dao.linksOf(row.trackKey)
                    .firstOrNull {
                        it.sourceKind == TrackLinkRow.SERVER &&
                            it.sourceId == row.serverId.toString()
                    }
                if (link != null) {
                    val kind = if (field == SyncField.RATING) OpKind.RATE else OpKind.STAR
                    val payload = row.oldValue ?: "0"
                    outbox.enqueue(
                        NewOp(row.serverId, kind, row.trackKey, link.sourceTrackId, payload)
                    )
                }
            }
        }
        dao.markUndone(rows.map { it.id })
        return rows.size
    }

    private fun enqueue(item: PlanItem, value: String?) {
        val kind = if (item.field == SyncField.RATING) OpKind.RATE else OpKind.STAR
        outbox.enqueue(NewOp(item.serverId, kind, item.key.value, item.remoteSongId, value ?: "0"))
    }

    private fun writeOverlay(key: TrackKey, field: SyncField, value: String?, now: Long) {
        val old = dao.state(key.value) ?: UserTrackState(key.value)
        dao.upsertState(
            if (field == SyncField.RATING) {
                old.copy(rating = normalizeRating(value?.toIntOrNull()), ratingAt = now)
            } else {
                old.copy(starred = value == "1", starredAt = now)
            }
        )
    }

    private fun recordBase(item: PlanItem, value: String?, now: Long) {
        val old = dao.syncState(item.key.value, item.serverId)
        dao.upsertSyncState(
            rebased(
                old ?: SyncStateRow(item.key.value, item.serverId, false, null, false, null, now),
                item.field,
                value,
                now
            )
        )
    }

    private fun rebased(
        base: SyncStateRow,
        field: SyncField,
        value: String?,
        now: Long
    ): SyncStateRow = if (field == SyncField.RATING) {
        base.copy(
            ratingKnown = true,
            lastRating = normalizeRating(value?.toIntOrNull()),
            lastSyncedAt = now
        )
    } else {
        base.copy(starKnown = true, lastStarred = value == "1", lastSyncedAt = now)
    }

    private companion object {
        const val TARGET_OVERLAY = "OVERLAY"
        const val TARGET_SERVER = "SERVER"
        const val LOG_KEEP_MS = 30L * 24 * 60 * 60 * 1000
    }
}
