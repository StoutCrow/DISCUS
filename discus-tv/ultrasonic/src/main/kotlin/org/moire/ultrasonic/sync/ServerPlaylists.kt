/*
 * ServerPlaylists.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import org.moire.ultrasonic.data.MetaDatabase
import org.moire.ultrasonic.data.MirrorPlaylist
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.moire.ultrasonic.data.overlay.PlaylistBackupRow
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.playlist.PlaylistMerge
import org.moire.ultrasonic.service.MusicService

/**
 * Edits of server playlists made on the device: the mirror shows the change at once and the
 * outbox carries it to the server (so it also works offline). Each change remembers the list
 * the server held before the first waiting edit; when it is sent, a server list that changed
 * in the meantime is merged three ways (base, device, server: rules in [PlaylistMerge]) and
 * the server's list is backed up first. Ops target `S<playlist id>`; a playlist made on the
 * device has a temporary `new-` id until the server answers. Blocking: call off the main thread.
 */
class ServerPlaylists(
    private val dao: OverlayDao,
    private val outbox: Outbox,
    private val metaDb: (Int) -> MetaDatabase,
    private val clock: () -> Long = System::currentTimeMillis
) {
    /** Playlists of [serverId] with a change still waiting: the mirror keeps their device version. */
    fun pendingIds(serverId: Int): Set<String> = dao.allOps()
        .filter { it.serverId == serverId && it.targetKey.startsWith(TARGET) }
        .mapTo(HashSet()) { it.targetKey.removePrefix(TARGET) }

    @Synchronized
    fun create(serverId: Int, name: String, songIds: List<String>): String {
        val id = LibraryMirror.NEW_PLAYLIST_PREFIX + clock()
        metaDb(serverId).mirrorPlaylistDao().replace(MirrorPlaylist(id, name), songIds)
        outbox.enqueue(
            NewOp(
                serverId,
                OpKind.PL_CREATE,
                TARGET + id,
                null,
                PlaylistPayload(name, songIds).encode()
            )
        )
        return id
    }

    /** Makes [playlistId] hold [songIds] (and [name], when given). */
    @Synchronized
    fun replace(serverId: Int, playlistId: String, songIds: List<String>, name: String? = null) {
        val dao = metaDb(serverId).mirrorPlaylistDao()
        val row = dao.playlist(playlistId) ?: MirrorPlaylist(playlistId, name ?: "")
        val waiting = this.dao.opByCoalesceKey(coalesceKey(serverId, playlistId))
            ?.let { PlaylistPayload.decode(it.payload) }
        // The base is what the server held before the first waiting edit.
        val base = if (waiting != null) waiting.base else dao.trackIds(playlistId)
        val newRow = row.copy(name = name ?: row.name)
        dao.replace(newRow, songIds)
        outbox.enqueue(
            NewOp(
                serverId,
                OpKind.PL_REPLACE,
                TARGET + playlistId,
                playlistId.takeUnless { it.startsWith(LibraryMirror.NEW_PLAYLIST_PREFIX) },
                PlaylistPayload(
                    name = newRow.name,
                    songIds = songIds,
                    base = base,
                    comment = waiting?.comment ?: row.comment,
                    public = waiting?.public ?: row.public
                ).encode()
            )
        )
    }

    fun add(serverId: Int, playlistId: String, songIds: List<String>) =
        replace(serverId, playlistId, current(serverId, playlistId) + songIds)

    fun removeAt(serverId: Int, playlistId: String, index: Int) {
        val list = current(serverId, playlistId).toMutableList()
        if (index in list.indices) list.removeAt(index)
        replace(serverId, playlistId, list)
    }

    fun move(serverId: Int, playlistId: String, from: Int, to: Int) {
        val list = current(serverId, playlistId).toMutableList()
        if (from !in list.indices || to !in list.indices) return
        list.add(to, list.removeAt(from))
        replace(serverId, playlistId, list)
    }

    /** Name, comment and public flag; the songs stay as they are. */
    @Synchronized
    fun update(
        serverId: Int,
        playlistId: String,
        name: String?,
        comment: String?,
        public: Boolean
    ) {
        val dao = metaDb(serverId).mirrorPlaylistDao()
        dao.playlist(playlistId)?.let {
            dao.putPlaylist(
                it.copy(name = name ?: it.name, comment = comment.orEmpty(), public = public)
            )
        }
        replace(serverId, playlistId, current(serverId, playlistId), name)
        // replace() copied the old comment/flag into the op: put the new ones in.
        val op = this.dao.opByCoalesceKey(coalesceKey(serverId, playlistId)) ?: return
        val payload = PlaylistPayload.decode(
            op.payload
        ).copy(comment = comment.orEmpty(), public = public)
        outbox.enqueue(
            NewOp(serverId, OpKind.valueOf(op.kind), op.targetKey, op.remoteId, payload.encode())
        )
    }

    @Synchronized
    fun delete(serverId: Int, playlistId: String) {
        metaDb(serverId).mirrorPlaylistDao().delete(playlistId)
        outbox.enqueue(
            NewOp(
                serverId,
                OpKind.PL_DELETE,
                TARGET + playlistId,
                playlistId.takeUnless { it.startsWith(LibraryMirror.NEW_PLAYLIST_PREFIX) },
                null
            )
        )
    }

    fun current(serverId: Int, playlistId: String): List<String> =
        metaDb(serverId).mirrorPlaylistDao().trackIds(playlistId)

    /**
     * The list to send for a waiting replace: the device list when the server did not change
     * since [PlaylistPayload.base], otherwise the three-way merge. Backs up the server list
     * before it is overwritten.
     */
    fun resolve(
        serverId: Int,
        remoteId: String,
        payload: PlaylistPayload,
        remote: List<String>
    ): List<String> {
        // No base: a linked local playlist, already merged and backed up by PlaylistSync.
        val base = payload.base ?: return payload.songIds
        val result = PlaylistMerge.merge(base, payload.songIds, remote).merged
        if (result != remote) {
            dao.insertPlaylistBackup(
                PlaylistBackupRow(
                    serverId = serverId,
                    remoteId = remoteId,
                    takenAt = clock(),
                    name = payload.name ?: "",
                    songIds = remote.joinToString("\n")
                )
            )
        }
        return result
    }

    /** After the server accepted a change: a device-made playlist takes its real id. */
    fun onSent(op: PendingOpRow, createdRemoteId: String?) {
        if (!op.targetKey.startsWith(TARGET) || createdRemoteId == null) return
        val tempId = op.targetKey.removePrefix(TARGET)
        if (tempId !=
            createdRemoteId
        ) {
            metaDb(op.serverId).mirrorPlaylistDao().rename(tempId, createdRemoteId)
        }
    }

    /** Sends one waiting server-playlist change through [service]. */
    fun send(service: MusicService, op: PendingOpRow): SendResult {
        val payload = PlaylistPayload.decode(op.payload)
        val remoteId = op.remoteId ?: return SendResult.Rejected("no playlist id")
        val remote = service.getPlaylist(remoteId, payload.name ?: "")
        val ids = resolve(op.serverId, remoteId, payload, remote.getTracks().map { it.id })
        // Replaces the whole list on Subsonic-compatible servers (keeps id and name).
        service.createPlaylist(remoteId, null, ids.map { Track(id = it) })
        val info = service.getPlaylists(true).firstOrNull { it.id == remoteId }
            ?: return SendResult.Ok
        val name = payload.name ?: info.name
        val comment = payload.comment ?: info.comment
        val public = payload.public ?: info.public ?: false
        val sameMeta = Triple(name, comment, public) ==
            Triple(info.name, info.comment, info.public ?: false)
        if (!sameMeta) service.updatePlaylist(remoteId, name, comment, public)
        return SendResult.Ok
    }

    companion object {
        const val TARGET = "S"

        fun coalesceKey(serverId: Int, playlistId: String) = "$serverId|pl|$TARGET$playlistId"
    }
}
