/*
 * PendingOps.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.moire.ultrasonic.data.overlay.SyncStateRow

/** What a waiting change does on its server. */
enum class OpKind(val family: String) {
    /** Payload "0".."5": the rating (0 clears it). */
    RATE("rate"),

    /** Payload "1" star or "0" unstar. */
    STAR("star"),

    /** Make a playlist on the server. [PendingOpRow.targetKey] is the local playlist id. */
    PL_CREATE("pl"),

    /** Make the server's playlist hold exactly the payload's songs (and name). */
    PL_REPLACE("pl"),

    PL_DELETE("pl"),

    /** A finished play to report. Target is `songId@playTimeMs`, so plays never coalesce. Payload is the play time in ms. */
    SCROBBLE("scrobble"),

    /** Target and remote id are the song, the payload is the name of a mark or empty for none. */
    TASTE("taste")
}

/** A change to queue. */
data class NewOp(
    val serverId: Int,
    val kind: OpKind,
    val targetKey: String,
    val remoteId: String?,
    val payload: String?
) {
    val coalesceKey: String get() = "$serverId|${kind.family}|$targetKey"
}

/** The songs and name of a playlist change, as text in [PendingOpRow.payload]. */
data class PlaylistPayload(
    val name: String?,
    val songIds: List<String>,
    /** The overlay track keys of the same songs (the merge base once the send succeeded). */
    val keys: List<String> = emptyList(),
    /**
     * Server-playlist edits: the song ids the server held when the device started editing.
     * Null when unknown; then the device list is sent as it is.
     */
    val base: List<String>? = null,
    val comment: String? = null,
    val public: Boolean? = null
) {
    fun encode(): String {
        val lines = ArrayList<String>()
        lines += name.orEmpty().replace('\n', ' ')
        lines += songIds
        lines += KEYS_MARK
        lines += keys
        if (base != null) {
            lines += BASE_MARK
            lines += base
        }
        if (comment != null || public != null) {
            lines += META_MARK
            lines += comment.orEmpty().replace('\n', ' ')
            lines += public?.toString().orEmpty()
        }
        return lines.joinToString("\n")
    }

    companion object {
        private const val KEYS_MARK = "\u0001keys"
        private const val BASE_MARK = "\u0001base"
        private const val META_MARK = "\u0001meta"

        fun decode(text: String?): PlaylistPayload {
            val lines = text.orEmpty().split('\n')
            val rest = lines.drop(1)
            val meta = rest.indexOf(META_MARK)
            val body = (if (meta >= 0) rest.take(meta) else rest).filter { it.isNotEmpty() }
            val keysAt = body.indexOf(KEYS_MARK)
            val baseAt = body.indexOf(BASE_MARK)
            val idsEnd = listOf(keysAt, baseAt).filter { it >= 0 }.minOrNull() ?: body.size
            val keysEnd = if (baseAt > keysAt) baseAt else body.size
            val metaLines = if (meta >= 0) rest.drop(meta + 1) else emptyList()
            return PlaylistPayload(
                name = lines.firstOrNull()?.takeIf { it.isNotEmpty() },
                songIds = body.take(idsEnd),
                keys = if (keysAt >= 0) body.subList(keysAt + 1, keysEnd) else emptyList(),
                base = if (baseAt >= 0) body.drop(baseAt + 1) else null,
                comment = metaLines.getOrNull(0)?.takeIf { meta >= 0 },
                public = metaLines.getOrNull(1)?.toBooleanStrictOrNull()
            )
        }
    }
}

/** The outcome of folding a new change into the one already waiting for the same target. */
sealed interface Coalesced {
    /** Store this row (replacing the old one). */
    data class Put(val op: NewOp, val keepCreatedAt: Boolean) : Coalesced

    /** Nothing needs to reach the server any more: remove the old row, store nothing. */
    data object Cancel : Coalesced
}

/** Pure rules for merging two waiting changes of the same family and target. */
object OpCoalescer {
    fun merge(existing: PendingOpRow?, incoming: NewOp): Coalesced {
        if (existing == null || incoming.kind.family != "pl") {
            return Coalesced.Put(incoming, keepCreatedAt = false)
        }
        val old = OpKind.valueOf(existing.kind)
        return when {
            // Never reached the server: a delete leaves nothing to do, an edit stays a create.
            old == OpKind.PL_CREATE && incoming.kind == OpKind.PL_DELETE -> Coalesced.Cancel

            old == OpKind.PL_CREATE && incoming.kind == OpKind.PL_REPLACE ->
                Coalesced.Put(incoming.copy(kind = OpKind.PL_CREATE), keepCreatedAt = true)

            else -> Coalesced.Put(incoming, keepCreatedAt = false)
        }
    }
}

/** 30 s doubling to a 6 h cap. */
object OutboxBackoff {
    const val BASE_MS = 30_000L
    const val CAP_MS = 6 * 60 * 60 * 1000L
    const val MAX_ATTEMPTS = 20
    private const val MAX_SHIFT = 20

    fun delayMs(attemptsSoFar: Int): Long =
        minOf(CAP_MS, BASE_MS shl attemptsSoFar.coerceIn(0, MAX_SHIFT))
}

/** The queue of changes waiting for a server. All access is blocking: call it off the main thread. */
class Outbox(
    private val dao: OverlayDao,
    private val clock: () -> Long = System::currentTimeMillis,
    /** Called after a change was stored, so a worker can be scheduled. */
    private val onQueued: () -> Unit = {}
) {
    @Synchronized
    fun enqueue(op: NewOp) {
        if (store(op)) onQueued()
    }

    /** Queues many changes and tells the scheduler once. */
    @Synchronized
    fun enqueueAll(ops: List<NewOp>) {
        var any = false
        for (op in ops) any = store(op) || any
        if (any) onQueued()
    }

    /** True when a row was stored (false when the change cancelled a waiting one). */
    private fun store(op: NewOp): Boolean {
        val now = clock()
        val existing = dao.opByCoalesceKey(op.coalesceKey)
        when (val merged = OpCoalescer.merge(existing, op)) {
            Coalesced.Cancel -> {
                existing?.let { dao.deleteOp(it.id) }
                return false
            }

            is Coalesced.Put -> {
                val o = merged.op
                dao.putOp(
                    PendingOpRow(
                        serverId = o.serverId,
                        kind = o.kind.name,
                        targetKey = o.targetKey,
                        remoteId = o.remoteId,
                        payload = o.payload,
                        coalesceKey = o.coalesceKey,
                        createdAt = if (merged.keepCreatedAt &&
                            existing != null
                        ) {
                            existing.createdAt
                        } else {
                            now
                        },
                        updatedAt = maxOf(now, (existing?.updatedAt ?: 0L) + 1)
                    )
                )
                return true
            }
        }
    }

    fun pendingCount(): Int = dao.pendingCount()
}

/** What happened when one change was sent. */
sealed interface SendResult {
    data object Ok : SendResult

    /** A playlist was made on the server; [remoteId] is its new id. Counts as sent. */
    data class Created(val remoteId: String) : SendResult

    /** Network trouble or a server error: try again later. */
    data class Retry(val message: String?) : SendResult

    /** The server has no such method (rating, for instance): drop it and remember. */
    data class Unsupported(val message: String?) : SendResult

    /** Wrong or expired credentials: pause every change of this server. */
    data class AuthFailed(val message: String?) : SendResult

    /** The server refused this one change for good (song gone): drop it. */
    data class Rejected(val message: String?) : SendResult
}

fun interface OpSender {
    fun send(op: PendingOpRow): SendResult
}

/** What a run of [OutboxProcessor] did, for the notification and the tests. */
data class OutboxRun(
    val sent: Int = 0,
    val retried: Int = 0,
    val dropped: Int = 0,
    val pausedServers: Set<Int> = emptySet(),
    val unsupportedServers: Set<Int> = emptySet()
)

/**
 * Sends due changes. A server that fails is left alone for the rest of the run, so a dead
 * network costs one request per server, not one per change.
 */
class OutboxProcessor(
    private val dao: OverlayDao,
    private val sender: OpSender,
    private val clock: () -> Long = System::currentTimeMillis,
    private val onUnsupported: (serverId: Int, kind: OpKind) -> Unit = { _, _ -> },
    private val onSent: (op: PendingOpRow, createdRemoteId: String?) -> Unit = { _, _ -> }
) {
    // One run at a time: the worker and the library sync both call this, and a second run
    // in parallel would send the same change twice (two playlists for one create).
    @Synchronized
    @Suppress("CyclomaticComplexMethod")
    fun runDue(batch: Int = BATCH, onlyKinds: Set<OpKind>? = null): OutboxRun {
        var run = OutboxRun()
        val blocked = HashSet<Int>()
        while (true) {
            val rows = if (onlyKinds == null) {
                dao.dueOps(clock(), batch)
            } else {
                dao.dueOpsOfKinds(clock(), onlyKinds.map { it.name }, batch)
            }
            val due = rows.filter { it.serverId !in blocked }
            if (due.isEmpty()) return run
            for (op in due) {
                if (op.serverId in blocked) continue
                run = apply(op, sender.send(op), run, blocked)
            }
        }
    }

    private fun apply(
        op: PendingOpRow,
        result: SendResult,
        run: OutboxRun,
        blocked: MutableSet<Int>
    ): OutboxRun = when (result) {
        SendResult.Ok, is SendResult.Created -> {
            recordBase(op)
            // The playlist link and the agreed list are recorded before the row goes away.
            onSent(op, (result as? SendResult.Created)?.remoteId)
            dao.deleteOpIfUnchanged(op.id, op.updatedAt)
            run.copy(sent = run.sent + 1)
        }

        is SendResult.Retry -> {
            blocked += op.serverId
            if (op.attempts + 1 >= OutboxBackoff.MAX_ATTEMPTS) {
                // The overlay still holds the value; the next sync run pushes it again.
                dao.deleteOpIfUnchanged(op.id, op.updatedAt)
                run.copy(dropped = run.dropped + 1)
            } else {
                val next = clock() + OutboxBackoff.delayMs(op.attempts)
                dao.markOpFailed(op.id, op.updatedAt, next, result.message)
                run.copy(retried = run.retried + 1)
            }
        }

        is SendResult.AuthFailed -> {
            blocked += op.serverId
            dao.setServerPaused(op.serverId, true)
            run.copy(pausedServers = run.pausedServers + op.serverId)
        }

        is SendResult.Unsupported -> {
            onUnsupported(op.serverId, OpKind.valueOf(op.kind))
            dao.deleteOpIfUnchanged(op.id, op.updatedAt)
            run.copy(
                dropped = run.dropped + 1,
                unsupportedServers =
                    run.unsupportedServers + op.serverId
            )
        }

        is SendResult.Rejected -> {
            dao.deleteOpIfUnchanged(op.id, op.updatedAt)
            run.copy(dropped = run.dropped + 1)
        }
    }

    /** After a send, the value on the server is the new agreed base for that song. */
    private fun recordBase(op: PendingOpRow) {
        val kind = OpKind.valueOf(op.kind)
        if (kind != OpKind.RATE && kind != OpKind.STAR) return
        val old = dao.syncState(op.targetKey, op.serverId)
        val rating = if (kind ==
            OpKind.RATE
        ) {
            normalizeRating(op.payload?.toIntOrNull())
        } else {
            old?.lastRating
        }
        val starred = if (kind == OpKind.STAR) op.payload == "1" else old?.lastStarred
        dao.upsertSyncState(
            SyncStateRow(
                trackKey = op.targetKey,
                serverId = op.serverId,
                ratingKnown = kind == OpKind.RATE || old?.ratingKnown == true,
                lastRating = rating,
                starKnown = kind == OpKind.STAR || old?.starKnown == true,
                lastStarred = starred,
                lastSyncedAt = clock()
            )
        )
    }

    private companion object {
        const val BATCH = 50
    }
}
