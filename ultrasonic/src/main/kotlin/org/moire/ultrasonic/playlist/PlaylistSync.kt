/*
 * PlaylistSync.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.playlist

import org.moire.ultrasonic.data.overlay.LocalPlaylistItemRow
import org.moire.ultrasonic.data.overlay.LocalPlaylistRow
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.moire.ultrasonic.data.overlay.PlaylistBackupRow
import org.moire.ultrasonic.data.overlay.PlaylistLinkRow
import org.moire.ultrasonic.data.overlay.TrackLinkRow
import org.moire.ultrasonic.sync.NewOp
import org.moire.ultrasonic.sync.OpKind
import org.moire.ultrasonic.sync.Outbox
import org.moire.ultrasonic.sync.PlaylistPayload
import org.moire.ultrasonic.sync.TrackIdentity
import org.moire.ultrasonic.sync.TrackKeyResolver
import org.moire.ultrasonic.sync.TrackSource

/** A song of a server playlist. */
data class ServerSong(val songId: String, val identity: TrackIdentity)

/** A playlist as the server holds it now. [changed] is the server's own change stamp, if it sends one. */
data class ServerPlaylist(
    val remoteId: String,
    val name: String,
    val songs: List<ServerSong>,
    val changed: String? = null
)

/** The dry-run line for one linked playlist. */
data class PlaylistPlan(
    val localId: Long,
    val serverId: Int,
    val remoteId: String,
    val result: PlaylistMergeResult,
    /** The newer name, when the sides differ (the server wins a tie). */
    val name: String?,
    /** Local songs the server does not have (card-only files): they stay on the device. */
    val deviceOnly: Int,
    /** A change for this playlist is still waiting to be sent: nothing is planned until it is. */
    val pending: Boolean
)

/** The dry run of making a new server playlist from a local one. */
data class CreatePlan(
    val localId: Long,
    val serverId: Int,
    val name: String,
    /** Songs that exist on the server and will be sent. */
    val sendable: Int,
    /** Songs only on this device: they stay here. */
    val deviceOnly: Int
)

/**
 * Local playlists, and the opt-in link that keeps one in step with a server playlist. Edits to
 * a server are queued in the [Outbox] (so they survive being offline); the list that both sides
 * agreed on is only recorded once the server confirmed ([onSent]).
 */
class PlaylistSync(
    private val dao: OverlayDao,
    private val resolver: TrackKeyResolver,
    private val outbox: Outbox,
    private val clock: () -> Long = System::currentTimeMillis
) {
    /** Saves a parsed and matched playlist file as a local playlist. Unmatched entries stay as "missing". */
    @Synchronized
    fun createLocal(
        name: String,
        matches: List<EntryMatch>,
        rules: List<PathRule> = emptyList()
    ): Long {
        val now = clock()
        val id = dao.insertPlaylist(
            LocalPlaylistRow(
                name = name,
                comment = null,
                createdAt = now,
                updatedAt = now,
                pathRules = rules.takeIf { it.isNotEmpty() }?.let { PathRule.encodeAll(it) }
            )
        )
        dao.putPlaylistItems(
            matches.mapIndexed { i, m ->
                LocalPlaylistItemRow(
                    playlistId = id,
                    position = i,
                    trackKey = m.ref,
                    rawPath = m.entry.path,
                    title = m.entry.title,
                    artist = m.entry.artist,
                    album = m.entry.album,
                    durationSec = m.entry.durationSec,
                    matchTier = m.tier?.name
                )
            }
        )
        return id
    }

    /** The "Keep in sync" switch: links a local playlist to [remoteId] on [serverId] with [baseKeys] as the starting agreement. */
    @Synchronized
    fun link(
        localId: Long,
        serverId: Int,
        remoteId: String,
        baseKeys: List<String>,
        baseName: String?
    ) {
        dao.upsertPlaylistLink(
            PlaylistLinkRow(
                localId,
                serverId,
                remoteId,
                baseKeys.joinToString("\n"),
                null,
                baseName
            )
        )
    }

    fun plan(localId: Long, serverId: Int, snapshot: ServerPlaylist): PlaylistPlan? {
        val link = dao.playlistLinks(localId).firstOrNull { it.serverId == serverId } ?: return null
        return planWith(link, serverId, snapshot)
    }

    /**
     * The dry run of linking [localId] to an existing server playlist for the first time. Nothing is
     * stored: there is no link yet and no agreed list, so both lists count as added and the
     * result is their union (the server's order first). Null if the local playlist is gone.
     */
    fun planFirstLink(localId: Long, serverId: Int, snapshot: ServerPlaylist): PlaylistPlan? {
        val local = dao.playlist(localId) ?: return null
        val transient = PlaylistLinkRow(localId, serverId, snapshot.remoteId, "", null, local.name)
        return planWith(transient, serverId, snapshot)
    }

    /** The user said yes to a [planFirstLink] dry run: links the lists and applies the plan. */
    @Synchronized
    fun confirmFirstLink(plan: PlaylistPlan, snapshot: ServerPlaylist) {
        val local = dao.playlist(plan.localId) ?: return
        if (plan.result.action == PlaylistSyncAction.NONE && plan.name == null) {
            link(plan.localId, plan.serverId, plan.remoteId, plan.result.merged, local.name)
            return
        }
        apply(plan, snapshot)
    }

    /** What making a new server playlist from [localId] would send. Nothing is stored. */
    fun planCreate(localId: Long, serverId: Int): CreatePlan? {
        val local = dao.playlist(localId) ?: return null
        val items = dao.playlistItems(localId).mapNotNull { it.trackKey }
        val sendable = items.filter { hasServerLink(it, serverId) }
        return CreatePlan(localId, serverId, local.name, sendable.size, items.size - sendable.size)
    }

    /** Queues the creation (it survives being offline); the link is stored once the server confirmed. */
    @Synchronized
    fun confirmCreate(plan: CreatePlan): Boolean {
        val keys = dao.playlistItems(plan.localId).mapNotNull { it.trackKey }
            .filter { hasServerLink(it, plan.serverId) }
        if (keys.isEmpty()) return false
        val ids = keys.mapNotNull { serverIdOf(it, plan.serverId) }
        outbox.enqueue(
            NewOp(
                serverId = plan.serverId,
                kind = OpKind.PL_CREATE,
                targetKey = "L${plan.localId}",
                remoteId = null,
                payload = PlaylistPayload(plan.name, ids, keys).encode()
            )
        )
        return true
    }

    /** True when [undoLastPush] has a saved earlier version to put back. */
    fun canUndoPush(localId: Long): Boolean = dao.playlistLinks(localId).any {
        dao.playlistBackups(it.serverId, it.remoteId).isNotEmpty()
    }

    private fun planWith(
        link: PlaylistLinkRow,
        serverId: Int,
        snapshot: ServerPlaylist
    ): PlaylistPlan? {
        val localId = link.localId
        val local = dao.playlist(localId) ?: return null
        val remoteKeys = snapshot.songs.mapNotNull {
            resolver.resolve(it.identity, TrackSource.server(serverId, it.songId))?.value
        }
        val items = dao.playlistItems(localId).mapNotNull { it.trackKey }
        val mappable = items.filter { hasServerLink(it, serverId) }
        val base = link.baseTrackKeys.lines().filter { it.isNotEmpty() }
        val pending = dao.opByCoalesceKey(coalesceKey(serverId, localId)) != null
        val result = if (pending) {
            PlaylistMerge.merge(mappable, mappable, mappable)
        } else {
            PlaylistMerge.merge(base, mappable, remoteKeys)
        }
        val name = when {
            snapshot.name != link.baseName -> snapshot.name
            local.name != link.baseName -> local.name
            else -> null
        }
        return PlaylistPlan(
            localId,
            serverId,
            snapshot.remoteId,
            result,
            name,
            items.size - mappable.size,
            pending
        )
    }

    /** Writes a plan from [plan]: the local list is updated now, the server change is queued. */
    @Synchronized
    fun apply(plan: PlaylistPlan, snapshot: ServerPlaylist) {
        if (plan.pending) return
        val action = plan.result.action
        if (action == PlaylistSyncAction.NONE && plan.name == null) return
        val local = dao.playlist(plan.localId) ?: return
        val serverSongs = snapshot.songs.associateBy { s ->
            resolver.resolve(s.identity, TrackSource.server(plan.serverId, s.songId))?.value
        }
        val pushes = action == PlaylistSyncAction.PUSH || action == PlaylistSyncAction.MERGE
        if (action == PlaylistSyncAction.PULL || action == PlaylistSyncAction.MERGE) {
            replaceLocalItems(plan, serverSongs)
        }
        val newName = plan.name ?: local.name
        if (newName != local.name) dao.renamePlaylist(local.id, newName, clock())
        if (pushes || (plan.name != null && plan.name != snapshot.name)) {
            backup(plan.serverId, snapshot)
            val keys = plan.result.merged
            val ids = keys.mapNotNull { serverSongs[it]?.songId ?: serverIdOf(it, plan.serverId) }
            outbox.enqueue(
                NewOp(
                    serverId = plan.serverId,
                    kind = OpKind.PL_REPLACE,
                    targetKey = "L${plan.localId}",
                    remoteId = plan.remoteId,
                    payload = PlaylistPayload(newName, ids, keys).encode()
                )
            )
        } else {
            // Pull only: the server already holds what we hold now.
            link(plan.localId, plan.serverId, plan.remoteId, plan.result.merged, newName)
        }
    }

    /** Restores the server playlist to the version before the last push, as a new queued change. */
    @Synchronized
    fun undoLastPush(serverId: Int, remoteId: String, localId: Long): Boolean {
        val last = dao.playlistBackups(serverId, remoteId).firstOrNull() ?: return false
        outbox.enqueue(
            NewOp(
                serverId,
                OpKind.PL_REPLACE,
                "L$localId",
                remoteId,
                PlaylistPayload(last.name, last.songIds.lines().filter { it.isNotEmpty() }).encode()
            )
        )
        dao.deletePlaylistBackups(listOf(last.id))
        return true
    }

    /** Called by the outbox processor after the server accepted a playlist change. */
    @Synchronized
    fun onSent(op: PendingOpRow, createdRemoteId: String?) {
        val kind = OpKind.valueOf(op.kind)
        if (kind.family != "pl" || kind == OpKind.PL_DELETE) return
        val localId = op.targetKey.removePrefix("L").toLongOrNull() ?: return
        val payload = PlaylistPayload.decode(op.payload)
        val remoteId = createdRemoteId ?: op.remoteId ?: return
        if (payload.keys.isNotEmpty()) {
            link(
                localId,
                op.serverId,
                remoteId,
                payload.keys,
                payload.name
            )
        }
    }

    private fun backup(serverId: Int, snapshot: ServerPlaylist) {
        val now = clock()
        dao.insertPlaylistBackup(
            PlaylistBackupRow(
                serverId = serverId,
                remoteId = snapshot.remoteId,
                takenAt = now,
                name = snapshot.name,
                songIds = snapshot.songs.joinToString("\n") { it.songId }
            )
        )
        val all = dao.playlistBackups(serverId, snapshot.remoteId)
        val expired = all.filterIndexed { i, b ->
            i >= KEEP_BACKUPS ||
                b.takenAt < now - KEEP_BACKUP_MS
        }
        if (expired.isNotEmpty()) dao.deletePlaylistBackups(expired.map { it.id })
    }

    private fun replaceLocalItems(plan: PlaylistPlan, serverSongs: Map<String?, ServerSong>) {
        val old = dao.playlistItems(plan.localId)
        val known = old.filter { it.trackKey != null }.associateBy { it.trackKey }
        val unpushable = old.filter {
            it.trackKey == null ||
                !hasServerLink(it.trackKey, plan.serverId)
        }
        val merged = plan.result.merged.mapIndexed { i, key ->
            val song = serverSongs[key]
            val before = known[key]
            LocalPlaylistItemRow(
                playlistId = plan.localId,
                position = i,
                trackKey = key,
                rawPath = before?.rawPath,
                title = song?.identity?.title ?: before?.title,
                artist = song?.identity?.artist ?: before?.artist,
                album = song?.identity?.album ?: before?.album,
                durationSec = song?.identity?.durationSec ?: before?.durationSec,
                matchTier = before?.matchTier
            )
        }
        val tail = unpushable.mapIndexed { i, row -> row.copy(position = merged.size + i) }
        dao.clearPlaylistItems(plan.localId)
        dao.putPlaylistItems(merged + tail)
    }

    private fun hasServerLink(key: String, serverId: Int): Boolean =
        serverIdOf(key, serverId) != null

    private fun serverIdOf(key: String, serverId: Int): String? = dao.linksOf(key)
        .firstOrNull { it.sourceKind == TrackLinkRow.SERVER && it.sourceId == serverId.toString() }
        ?.sourceTrackId

    companion object {
        private const val KEEP_BACKUPS = 5
        private const val KEEP_BACKUP_MS = 90L * 24 * 60 * 60 * 1000

        fun coalesceKey(serverId: Int, localId: Long) = "$serverId|pl|L$localId"
    }
}
