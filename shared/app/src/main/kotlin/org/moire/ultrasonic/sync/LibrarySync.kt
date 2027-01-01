/*
 * LibrarySync.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import kotlinx.coroutines.runBlocking
import org.moire.ultrasonic.data.MetaDatabase
import org.moire.ultrasonic.data.ServerSettingDao
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.moire.ultrasonic.data.overlay.TrackLinkRow
import org.moire.ultrasonic.data.overlay.UserTrackState
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.playlist.PlaylistPlan
import org.moire.ultrasonic.playlist.PlaylistSync
import org.moire.ultrasonic.playlist.ServerPlaylist
import org.moire.ultrasonic.playlist.ServerSong
import org.moire.ultrasonic.service.MusicService
import timber.log.Timber

/**
 * The server's ratings and stars once its library is mirrored: getStarred2 is the complete list
 * of starred songs, so every mirrored song not in it is reported unstarred (un-starring in
 * another client finally arrives), and every mirrored song with user data reports its rating.
 * Before the first complete mirror pass it falls back to [fallback].
 */
class MirrorSnapshotSource(
    private val service: (Int) -> MusicService,
    private val metaDb: (Int) -> MetaDatabase,
    private val overlay: OverlayDao,
    private val mirrored: (Int) -> Boolean,
    private val fallback: RemoteSnapshotSource
) : RemoteSnapshotSource {
    override fun fetch(serverId: Int): List<RemoteSong> {
        if (!mirrored(serverId)) return fallback.fetch(serverId)
        val starred = service(serverId).getStarred2().songs
        val tracks = metaDb(serverId).trackDao()
        // Songs starred on the device: when the server no longer stars them, that is news too.
        val deviceStarred = overlay.starredStates().flatMap { overlay.linksOf(it.trackKey) }
            .filter { it.sourceKind == TrackLinkRow.SERVER && it.sourceId == serverId.toString() }
            .map { it.sourceTrackId }
        val mirrorRows = tracks.withUserData() +
            deviceStarred.chunked(CHUNK).flatMap { tracks.byIds(it) }
        return merge(starred, mirrorRows)
    }

    companion object {
        private const val CHUNK = 500

        fun merge(starred: List<Track>, mirrorRows: List<Track>): List<RemoteSong> {
            val starredIds = starred.mapTo(HashSet()) { it.id }
            val others = mirrorRows.filter { it.id !in starredIds }.distinctBy { it.id }
            return starred.map { it.toRemote(true) } + others.map { it.toRemote(false) }
        }

        private fun Track.toRemote(isStarred: Boolean) = RemoteSong(
            songId = id,
            identity = TrackIdentity(artist, album, title, duration, musicBrainzId, path),
            rating = userRating,
            // A mirrored row is a full copy of the server's song: no rating means none.
            ratingReported = true,
            starred = isStarred
        )
    }
}

/**
 * Server play counts into the overlay. Subsonic has no "set play count", so the device's own
 * plays reach the server as scrobbles; this side only takes the larger of the two counts.
 */
class PlayCountPull(private val dao: OverlayDao, private val resolver: TrackKeyResolver) {
    fun pull(serverId: Int, rows: List<Track>): Int {
        var changed = 0
        for (t in rows.filter { (it.playCount ?: 0) > 0 }) {
            val count = t.playCount ?: 0
            val identity =
                TrackIdentity(t.artist, t.album, t.title, t.duration, t.musicBrainzId, t.path)
            val key = resolver.resolve(identity, TrackSource.server(serverId, t.id)) ?: continue
            val old = dao.state(key.value) ?: UserTrackState(key.value)
            if (count > old.playCount) {
                dao.upsertState(
                    old.copy(
                        playCount = count,
                        lastPlayedAt =
                            t.lastPlayed?.time ?: old.lastPlayedAt
                    )
                )
                changed++
            }
        }
        return changed
    }
}

/**
 * After the server accepted a rating or star, the mirror row says the same: otherwise the next
 * reconcile would read the old row as "the server changed it back" and pull the old value.
 */
object MirrorAfterSend {
    fun apply(db: MetaDatabase, op: PendingOpRow) {
        val id = op.remoteId ?: return
        when (OpKind.valueOf(op.kind)) {
            OpKind.RATE -> db.trackDao().setUserRating(
                id,
                normalizeRating(op.payload?.toIntOrNull())
            )

            OpKind.STAR -> db.trackDao().setStarred(id, op.payload == "1")

            else -> Unit
        }
    }
}

/** What one sync run did, for the log. Counts only: no names, no hosts. */
data class LibrarySyncRun(
    val more: Boolean = false,
    val mirror: MirrorResult? = null,
    val ratingsPulled: Int = 0,
    val ratingsQueued: Int = 0,
    val playCounts: Int = 0,
    val playlists: Int = 0
)

/**
 * One background sync of the active server, in the order that keeps each step's input fresh:
 * send waiting changes, mirror the library, reconcile ratings and stars, pull play counts,
 * reconcile linked playlists, send what that queued. Blocking; the worker gates it on power.
 */
@Suppress("LongParameterList")
class LibrarySync(
    private val processor: OutboxProcessor,
    private val servers: ServerSettingDao,
    private val configs: ServerConfigSource,
    private val engine: RatingSyncEngine,
    private val snapshots: RemoteSnapshotSource,
    private val playCounts: PlayCountPull,
    private val playlistSync: PlaylistSync,
    private val overlay: OverlayDao,
    private val service: (Int) -> MusicService,
    private val metaDb: (Int) -> MetaDatabase,
    private val mirrorFor: (Int) -> LibraryMirror,
    private val mirrorOn: () -> Boolean
) {
    fun run(activeServerId: Int, shouldStop: () -> Boolean): LibrarySyncRun {
        processor.runDue()
        var run = LibrarySyncRun()
        val result = mirror(activeServerId, shouldStop)
        if (result != null) {
            run = run.copy(mirror = result)
            if (!result.done) return run.copy(more = true)
        }
        val ids = runBlocking { servers.getAllServerIds() }
        SyncStatus.during(SyncJob.SERVER) {
            for (id in ids) {
                if (shouldStop()) return run.copy(more = true)
                if (configs.config(id).mode == SyncMode.OFF) continue
                SyncStatus.show(SyncStage.RATINGS)
                run = reconcile(id, run)
            }
        }
        processor.runDue()
        return run
    }

    /**
     * Brings the device copy of the active server's library up to date; writes nothing to the
     * server. The preview runs this too: planning on an older copy misses changes that [run]
     * would then make. Null when the library is not mirrored.
     */
    fun mirror(activeServerId: Int, shouldStop: () -> Boolean): MirrorResult? =
        if (mirrorOn() && activeServerId > 0) {
            SyncStatus.during(SyncJob.SERVER) { mirrorFor(activeServerId).run(shouldStop) }
        } else {
            null
        }

    @Suppress("TooGenericExceptionCaught") // one server failing must not stop the others
    private fun reconcile(serverId: Int, run: LibrarySyncRun): LibrarySyncRun = try {
        val applied = engine.apply(engine.plan(serverId, snapshots.fetch(serverId)))
        val counts = playCounts.pull(serverId, metaDb(serverId).trackDao().withUserData())
        run.copy(
            ratingsPulled = run.ratingsPulled + applied.pulled,
            ratingsQueued = run.ratingsQueued + applied.queued,
            playCounts = run.playCounts + counts,
            playlists = run.playlists + reconcilePlaylists(serverId)
        )
    } catch (e: Exception) {
        Timber.w("Sync of server %d failed: %s", serverId, e.javaClass.simpleName)
        run
    }

    /** Linked device playlists: plan and apply, as the "Keep in sync" switch promised. */
    private fun reconcilePlaylists(serverId: Int): Int {
        val plans = planPlaylists(serverId)
        for ((plan, snapshot) in plans) playlistSync.apply(plan, snapshot)
        return plans.size
    }

    /** What [run] would do to the linked playlists of a server, for the preview. Blocking. */
    fun previewPlaylists(serverId: Int): List<PlaylistPreview> =
        planPlaylists(serverId).mapNotNull { (plan, snapshot) ->
            PlaylistPreview.of(overlay.playlist(plan.localId)?.name ?: snapshot.name, plan)
        }

    private fun planPlaylists(serverId: Int): List<Pair<PlaylistPlan, ServerPlaylist>> {
        val linked = overlay.playlists().mapNotNull { local ->
            overlay.playlistLinks(local.id).firstOrNull { it.serverId == serverId }?.let {
                local to
                    it
            }
        }
        return linked.mapNotNull { (local, link) ->
            val dir = service(serverId).getPlaylist(link.remoteId, local.name)
            val snapshot = ServerPlaylist(
                link.remoteId,
                dir.name ?: local.name,
                dir.getTracks().map {
                    ServerSong(
                        it.id,
                        TrackIdentity(
                            it.artist,
                            it.album,
                            it.title,
                            it.duration,
                            it.musicBrainzId,
                            it.path
                        )
                    )
                }
            )
            playlistSync.plan(local.id, serverId, snapshot)?.let { it to snapshot }
        }
    }
}
