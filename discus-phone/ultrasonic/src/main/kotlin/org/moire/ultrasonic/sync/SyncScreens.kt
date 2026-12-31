/*
 * SyncScreens.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import android.content.SharedPreferences
import android.text.format.DateUtils
import androidx.core.content.edit
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.SyncRunSummary
import org.moire.ultrasonic.playlist.DiffSummary
import org.moire.ultrasonic.playlist.PlaylistPlan
import org.moire.ultrasonic.playlist.PlaylistSyncAction

/** One line of the preview: what would change for one song. Plain data, so the screen only draws it. */
data class PreviewRow(
    val song: String,
    val field: SyncField,
    /** The value on this device ("none" is null). */
    val device: String?,
    val server: String?,
    val action: MergeAction,
    val conflict: Boolean
)

/** One linked playlist that would change. Its songs are counted on the side that is overwritten. */
data class PlaylistPreview(
    val name: String,
    /** The name both sides would get, when it changes. */
    val newName: String?,
    val action: PlaylistSyncAction,
    val changes: DiffSummary
) {
    companion object {
        /** Null when [plan] changes nothing. */
        fun of(name: String, plan: PlaylistPlan): PlaylistPreview? {
            if (plan.pending) return null
            if (plan.result.action == PlaylistSyncAction.NONE && plan.name == null) return null
            return PlaylistPreview(name, plan.name, plan.result.action, plan.result.summary)
        }
    }
}

/** The preview of one server: counts first, then the first [PreviewModel.MAX_ROWS] lines. */
data class ServerPreview(
    val serverId: Int,
    val serverName: String,
    val pulls: Int,
    val pushes: Int,
    val conflicts: Int,
    val rows: List<PreviewRow>,
    val moreRows: Int,
    val playlists: List<PlaylistPreview> = emptyList(),
    /** Set when the server could not be read; the counts are then zero. */
    val error: String? = null
) {
    val isEmpty: Boolean get() = pulls == 0 && pushes == 0 && playlists.isEmpty()
}

/** Turns plans into the preview screen's rows. */
class PreviewModel(private val dao: OverlayDao) {
    fun preview(
        serverName: String,
        plan: SyncPlan,
        playlists: List<PlaylistPreview> = emptyList()
    ): ServerPreview {
        val shown = plan.items.filter {
            it.decision.action == MergeAction.PULL || it.decision.action == MergeAction.PUSH
        }
        return ServerPreview(
            serverId = plan.serverId,
            serverName = serverName,
            pulls = plan.pulls,
            pushes = plan.pushes,
            conflicts = plan.conflicts,
            rows = shown.take(MAX_ROWS).map { row(it) },
            moreRows = (shown.size - MAX_ROWS).coerceAtLeast(0),
            playlists = playlists
        )
    }

    fun failed(serverId: Int, serverName: String, message: String?) =
        ServerPreview(serverId, serverName, 0, 0, 0, emptyList(), 0, error = message.orEmpty())

    private fun row(item: PlanItem): PreviewRow {
        val identity = dao.identity(item.key.value)
        val song = listOfNotNull(identity?.titleN?.takeIf { it.isNotEmpty() }, identity?.artistN)
            .filter { it.isNotEmpty() }
            .joinToString(" - ")
        return PreviewRow(
            song = song,
            field = item.field,
            device = item.local,
            server = item.remote,
            action = item.decision.action,
            conflict = item.decision.conflict
        )
    }

    companion object {
        const val MAX_ROWS = 200
    }
}

/** One waiting change as the Pending screen shows it. */
data class PendingRow(
    val id: Long,
    val serverId: Int,
    val kind: OpKind,
    /** The song or playlist, in words (may be empty). */
    val subject: String,
    /** The value being sent: a rating, "1"/"0" for a star, a count of songs for a playlist. */
    val value: String?,
    val attempts: Int,
    val lastError: String?,
    val paused: Boolean
)

/** The waiting changes, with retry and clear. Blocking: call off the main thread. */
class PendingModel(private val dao: OverlayDao) {
    fun rows(): List<PendingRow> = dao.allOps().map { op ->
        val kind = OpKind.valueOf(op.kind)
        val (subject, value) = when (kind) {
            OpKind.RATE, OpKind.STAR ->
                (dao.identity(op.targetKey)?.titleN.orEmpty()) to op.payload

            OpKind.SCROBBLE -> op.remoteId.orEmpty() to null

            OpKind.TASTE -> {
                val song = dao.tasteOfServer(op.serverId).find { it.songId == op.remoteId }
                song?.songKey?.substringAfter('|').orEmpty() to op.payload?.lowercase()
            }

            OpKind.PL_CREATE, OpKind.PL_REPLACE, OpKind.PL_DELETE -> {
                val payload = PlaylistPayload.decode(op.payload)
                payload.name.orEmpty() to payload.songIds.size.toString()
            }
        }
        PendingRow(
            op.id,
            op.serverId,
            kind,
            subject,
            value,
            op.attempts,
            op.lastError,
            op.paused
        )
    }

    fun retry(ids: List<Long>) {
        if (ids.isNotEmpty()) dao.retryOps(ids)
    }

    fun retryAll() = dao.retryAllNow()

    /**
     * Drops the given changes. The overlay keeps the user's value, so a dropped change is only
     * "not sent now": the next sync run sends it again if the server differs.
     */
    fun clear(ids: List<Long>) {
        if (ids.isNotEmpty()) dao.deleteOps(ids)
    }

    fun clearAll() = dao.deleteAllOps()
}

/** The sync log as the Undo screen shows it. */
class RunsModel(private val dao: OverlayDao, private val engine: RatingSyncEngine) {
    fun runs(limit: Int = MAX_RUNS): List<SyncRunSummary> = dao.recentRuns(limit)

    /** Returns how many changes were put back. */
    fun undo(runId: Long): Int = engine.undo(runId)

    private companion object {
        const val MAX_RUNS = 30
    }
}

/**
 * The one-time notice on the first open of the Sync screen: nothing is automatic, and every server
 * starts at Off. Shown once per install.
 */
class SyncFirstRunNotice(private val prefs: () -> SharedPreferences) {
    fun shouldShow(): Boolean = !prefs().getBoolean(KEY, false)

    fun markShown() = prefs().edit { putBoolean(KEY, true) }

    companion object {
        const val KEY = "syncNoticeShown"
    }
}

/**
 * Remembers and formats when a sync last completed successfully so the Sync screen can show
 * a human-readable "Last synced" summary across restarts.
 */
class SyncLastRun(private val prefs: () -> SharedPreferences) {
    fun timestamp(): Long = prefs().getLong(KEY, 0L)

    fun record(at: Long = System.currentTimeMillis()) {
        if (at > 0L) prefs().edit { putLong(KEY, at) }
    }

    fun formatSummary(now: Long = System.currentTimeMillis()): String {
        val last = timestamp()
        if (last <= 0L) return "Last synced: Never"
        val relative = DateUtils.getRelativeTimeSpanString(
            last,
            now,
            DateUtils.MINUTE_IN_MILLIS,
            DateUtils.FORMAT_ABBREV_RELATIVE
        )
        return "Last synced: $relative"
    }

    companion object {
        const val KEY = "syncLastSuccessAt"
    }
}
