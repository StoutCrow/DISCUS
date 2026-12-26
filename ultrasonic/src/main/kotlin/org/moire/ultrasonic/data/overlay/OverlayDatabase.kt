/*
 * OverlayDatabase.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data.overlay

import android.content.Context
import androidx.room.AutoMigration
import androidx.room.ColumnInfo
import androidx.room.Dao
import androidx.room.Database
import androidx.room.Entity
import androidx.room.Index
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.PrimaryKey
import androidx.room.Query
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.room.Transaction
import kotlinx.coroutines.flow.Flow
import org.moire.ultrasonic.service.Mark

/**
 * The user's own data about songs: ratings, stars, play counts, the queue of changes waiting
 * for a server, local playlists. It lives apart from the catalogs because those are rebuilt
 * (and may be dropped) while this must never be lost: **no destructive fallback, ever.**
 * Every later change is an explicit [androidx.room.migration.Migration] with a test.
 * It is included in Auto Backup (see backup_rules.xml); it holds no passwords.
 */
@Database(
    entities = [
        TrackIdentityRow::class,
        TrackLinkRow::class,
        UserTrackState::class,
        SyncStateRow::class,
        PendingOpRow::class,
        SyncLogRow::class,
        LocalPlaylistRow::class,
        LocalPlaylistItemRow::class,
        PlaylistLinkRow::class,
        PlaylistBackupRow::class,
        FileTagRow::class,
        PlayRow::class,
        TasteRow::class
    ],
    // 2: the listening history. 3: likes and dislikes.
    autoMigrations = [AutoMigration(from = 1, to = 2), AutoMigration(from = 2, to = 3)],
    version = 3,
    exportSchema = true
)
abstract class OverlayDatabase : RoomDatabase() {
    abstract fun overlayDao(): OverlayDao

    companion object {
        const val DB_NAME = "discus-overlay"

        @Volatile
        private var instance: OverlayDatabase? = null

        fun getInstance(context: Context): OverlayDatabase = instance ?: synchronized(this) {
            instance ?: Room.databaseBuilder(
                context.applicationContext,
                OverlayDatabase::class.java,
                DB_NAME
            ).build().also { instance = it }
        }
    }
}

/** One song we know by key. Matching reads these rows (by mbid or title) to link new sightings. */
@Entity(
    tableName = "track_identity",
    indices = [Index("mbid"), Index("titleN")]
)
data class TrackIdentityRow(
    @PrimaryKey val trackKey: String,
    val mbid: String?,
    val artistN: String,
    val albumN: String,
    val titleN: String,
    val durationSec: Int?,
    val createdAt: Long
)

/** Where a song lives: a server (`SERVER`, sourceId = server id) or the card (`SD`, sourceId = volume). */
@Entity(
    tableName = "track_link",
    primaryKeys = ["sourceKind", "sourceId", "sourceTrackId"],
    indices = [Index("trackKey")]
)
data class TrackLinkRow(
    val sourceKind: String,
    val sourceId: String,
    /** The server's song id, or for `SD` the file path (stable, unlike the MediaStore id). */
    val sourceTrackId: String,
    val trackKey: String
) {
    companion object {
        const val SERVER = "SERVER"
        const val SD = "SD"
    }
}

/** The canonical value of my rating, star and plays of one song. Null rating is "unrated". */
@Entity(tableName = "user_track_state")
data class UserTrackState(
    @PrimaryKey val trackKey: String,
    val rating: Int? = null,
    val ratingAt: Long? = null,
    val starred: Boolean = false,
    val starredAt: Long? = null,
    val playCount: Int = 0,
    val lastPlayedAt: Long? = null
)

/** The last value we saw agreed with a server: the base of the three-way comparison. */
@Entity(tableName = "sync_state", primaryKeys = ["trackKey", "serverId"])
data class SyncStateRow(
    val trackKey: String,
    val serverId: Int,
    val ratingKnown: Boolean,
    val lastRating: Int?,
    val starKnown: Boolean,
    val lastStarred: Boolean?,
    val lastSyncedAt: Long
)

/** A change waiting to reach a server. [coalesceKey] is unique: a newer change replaces an older one. */
@Entity(
    tableName = "pending_op",
    indices = [Index(value = ["coalesceKey"], unique = true), Index("serverId", "nextAttemptAt")]
)
data class PendingOpRow(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val serverId: Int,
    val kind: String,
    /** A track key, or a playlist id. */
    val targetKey: String,
    /** The id of the song or playlist on [serverId]. */
    val remoteId: String?,
    val payload: String?,
    val coalesceKey: String,
    val createdAt: Long,
    /** Changes on every replace; a finished send only deletes the row if this is unchanged. */
    val updatedAt: Long,
    val attempts: Int = 0,
    val nextAttemptAt: Long = 0,
    val lastError: String? = null,
    val paused: Boolean = false
)

/** One applied change, kept 30 days so a run can be undone. */
@Entity(tableName = "sync_log", indices = [Index("runId"), Index("time")])
data class SyncLogRow(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val runId: Long,
    val time: Long,
    val serverId: Int,
    val trackKey: String,
    val field: String,
    val oldValue: String?,
    val newValue: String?,
    /** `device`, `server:<id>`, `import` ... */
    val source: String,
    /** Which side was changed: `OVERLAY` or `SERVER`. */
    val target: String,
    val undone: Boolean = false
)

/** A playlist kept on this device (from a file, or made here). */
@Entity(tableName = "local_playlist")
data class LocalPlaylistRow(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val name: String,
    val comment: String?,
    val createdAt: Long,
    val updatedAt: Long,
    /** Path rules used at import, `from=>to` per line, so a re-import repeats them. */
    val pathRules: String?
)

/** One entry of a local playlist. Entries that match no song keep their text and show as missing. */
@Entity(tableName = "local_playlist_item", primaryKeys = ["playlistId", "position"])
data class LocalPlaylistItemRow(
    val playlistId: Long,
    val position: Int,
    val trackKey: String?,
    val rawPath: String?,
    val title: String?,
    val artist: String?,
    val album: String?,
    val durationSec: Int?,
    val matchTier: String?
)

/** Keeps a local playlist in step with a playlist on a server (opt in per playlist). */
@Entity(tableName = "playlist_link", primaryKeys = ["localId", "serverId"])
data class PlaylistLinkRow(
    val localId: Long,
    val serverId: Int,
    val remoteId: String,
    /** Track keys at the last agreement, one per line (the merge base). */
    val baseTrackKeys: String,
    val baseChanged: String?,
    val baseName: String?
)

/** The remote list as it was before a destructive push, so "Undo last sync" can put it back. */
@Entity(tableName = "playlist_backup", indices = [Index("serverId", "remoteId")])
data class PlaylistBackupRow(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val serverId: Int,
    val remoteId: String,
    val takenAt: Long,
    val name: String?,
    /** The server's song ids, one per line, in order. */
    val songIds: String
)

/** Tags read from one file (kept here, not in the SD catalog whose rows are replaced on rescan). */
@Entity(tableName = "file_tag")
data class FileTagRow(
    @PrimaryKey val path: String,
    val dateModified: Long,
    val size: Long?,
    val mbid: String?,
    val fileRating: Int?,
    val filePlayCount: Int?,
    val tagStatus: Int,
    val readAt: Long,
    /** True once the file's rating has been offered to the overlay (it is imported once). */
    val ratingImported: Boolean = false
) {
    companion object {
        const val OK = 0
        const val ERROR = 1
    }
}

/**
 * One song that was listened to on this phone, with what is needed to show and play it again even
 * when the server is away. A song counts once it has played as long as a scrobble needs.
 */
@Entity(tableName = "play", indices = [Index("trackKey")])
data class PlayRow(
    /** When it started; the same listen is written again as it goes on. */
    @PrimaryKey val startedAt: Long,
    val trackKey: String,
    val trackId: String,
    val serverId: Int,
    val title: String?,
    val artist: String?,
    val artistId: String?,
    val album: String?,
    val albumId: String?,
    val parent: String?,
    val coverArt: String?,
    val path: String?,
    val suffix: String?,
    val durationSec: Int?,
    val playedMs: Long
)

/** A like or dislike: of a song of a server, or with server 0 of one that is only on the phone. */
@Entity(
    tableName = "taste",
    primaryKeys = ["serverId", "songId"],
    indices = [Index("songKey")]
)
data class TasteRow(
    val serverId: Int,
    /** The server's song id, or the path of a file. */
    val songId: String,
    /** The same for all copies of a song. */
    val songKey: String,
    /** The name of a [Mark]. */
    @ColumnInfo(name = "mark") val markName: String,
    val at: Long
) {
    val mark: Mark? get() = Mark.named(markName)
}

/** How often and when a song was last listened to on this phone. */
data class PlayCount(val trackKey: String, val plays: Int, val lastAt: Long)

/** One sync run as the undo list shows it. */
data class SyncRunSummary(val runId: Long, val time: Long, val changes: Int, val serverId: Int)

@Dao
@Suppress("TooManyFunctions")
interface OverlayDao {
    // Identity
    @Insert(onConflict = OnConflictStrategy.IGNORE)
    fun insertIdentity(row: TrackIdentityRow): Long

    @Query("SELECT * FROM track_identity WHERE trackKey = :key")
    fun identity(key: String): TrackIdentityRow?

    @Query("SELECT * FROM track_identity WHERE mbid = :mbid LIMIT 1")
    fun identityByMbid(mbid: String): TrackIdentityRow?

    @Query("SELECT * FROM track_identity WHERE titleN = :titleN")
    fun identitiesByTitle(titleN: String): List<TrackIdentityRow>

    @Query("UPDATE track_identity SET mbid = :mbid WHERE trackKey = :key AND mbid IS NULL")
    fun setMbid(key: String, mbid: String)

    // Links
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun upsertLink(row: TrackLinkRow)

    @Query(
        "SELECT * FROM track_link WHERE sourceKind = :kind AND sourceId = :sourceId " +
            "AND sourceTrackId = :trackId"
    )
    fun link(kind: String, sourceId: String, trackId: String): TrackLinkRow?

    /** The server's id of the song that the file at [path] holds. */
    @Query(
        "SELECT server.sourceTrackId FROM track_link AS phone JOIN track_link AS server " +
            "ON server.trackKey = phone.trackKey WHERE phone.sourceKind = 'SD' " +
            "AND phone.sourceTrackId = :path AND server.sourceKind = 'SERVER' " +
            "AND server.sourceId = :serverId LIMIT 1"
    )
    fun serverSongOf(path: String, serverId: String): String?

    @Query("SELECT * FROM track_link WHERE trackKey = :key")
    fun linksOf(key: String): List<TrackLinkRow>

    /** SD-card links of the given file paths (any volume). Keep chunks under 500. */
    @Query("SELECT * FROM track_link WHERE sourceKind = 'SD' AND sourceTrackId IN (:paths)")
    fun sdLinksByPaths(paths: List<String>): List<TrackLinkRow>

    @Query("SELECT * FROM track_link WHERE sourceKind = 'SD' AND trackKey IN (:keys)")
    fun sdLinksOfKeys(keys: List<String>): List<TrackLinkRow>

    @Query("SELECT * FROM track_link WHERE sourceKind = :kind AND sourceId = :sourceId")
    fun linksOfSource(kind: String, sourceId: String): List<TrackLinkRow>

    @Query(
        "DELETE FROM track_link WHERE sourceKind = 'SERVER' AND sourceId = :serverId"
    )
    fun deleteServerLinks(serverId: String)

    // User state
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun upsertState(row: UserTrackState)

    @Query("SELECT * FROM user_track_state WHERE trackKey = :key")
    fun state(key: String): UserTrackState?

    @Query("SELECT * FROM user_track_state WHERE trackKey IN (:keys)")
    fun statesOf(keys: List<String>): List<UserTrackState>

    @Query("SELECT * FROM user_track_state WHERE starred = 1")
    fun starredStates(): List<UserTrackState>

    // Sync base
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun upsertSyncState(row: SyncStateRow)

    @Query("SELECT * FROM sync_state WHERE trackKey = :key AND serverId = :serverId")
    fun syncState(key: String, serverId: Int): SyncStateRow?

    @Query("DELETE FROM sync_state WHERE serverId = :serverId")
    fun deleteSyncStates(serverId: Int)

    // Outbox
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun putOp(row: PendingOpRow): Long

    @Query("SELECT * FROM pending_op WHERE coalesceKey = :key")
    fun opByCoalesceKey(key: String): PendingOpRow?

    @Query(
        "SELECT * FROM pending_op WHERE paused = 0 AND nextAttemptAt <= :now " +
            "ORDER BY createdAt, id LIMIT :limit"
    )
    fun dueOps(now: Long, limit: Int): List<PendingOpRow>

    @Query(
        "SELECT * FROM pending_op WHERE paused = 0 AND nextAttemptAt <= :now " +
            "AND kind IN (:kinds) ORDER BY createdAt, id LIMIT :limit"
    )
    fun dueOpsOfKinds(now: Long, kinds: List<String>, limit: Int): List<PendingOpRow>

    @Query("SELECT * FROM pending_op ORDER BY createdAt, id")
    fun allOps(): List<PendingOpRow>

    @Query("SELECT COUNT(*) FROM pending_op")
    fun pendingCount(): Int

    @Query("SELECT COUNT(*) FROM pending_op")
    fun pendingCounts(): Flow<Int>

    @Query("SELECT MIN(nextAttemptAt) FROM pending_op WHERE paused = 0")
    fun earliestAttempt(): Long?

    @Query("DELETE FROM pending_op WHERE id = :id AND updatedAt = :updatedAt")
    fun deleteOpIfUnchanged(id: Long, updatedAt: Long): Int

    @Query(
        "UPDATE pending_op SET attempts = attempts + 1, nextAttemptAt = :next, " +
            "lastError = :error WHERE id = :id AND updatedAt = :updatedAt"
    )
    fun markOpFailed(id: Long, updatedAt: Long, next: Long, error: String?): Int

    @Query("UPDATE pending_op SET paused = :paused WHERE serverId = :serverId")
    fun setServerPaused(serverId: Int, paused: Boolean)

    /** "Send now": waiting changes become due and unpaused. */
    @Query("UPDATE pending_op SET nextAttemptAt = 0, paused = 0")
    fun retryAllNow()

    @Query("DELETE FROM pending_op WHERE serverId = :serverId")
    fun deleteOpsOfServer(serverId: Int)

    @Query("DELETE FROM pending_op WHERE id = :id")
    fun deleteOp(id: Long)

    @Query("DELETE FROM pending_op")
    fun deleteAllOps()

    // Log
    @Insert
    fun insertLog(rows: List<SyncLogRow>)

    @Query("SELECT * FROM sync_log WHERE runId = :runId AND undone = 0 ORDER BY id DESC")
    fun logOfRun(runId: Long): List<SyncLogRow>

    /** The latest runs that can still be undone, newest first. */
    @Query(
        "SELECT runId, MIN(time) AS time, COUNT(*) AS changes, MIN(serverId) AS serverId " +
            "FROM sync_log WHERE undone = 0 GROUP BY runId ORDER BY runId DESC LIMIT :limit"
    )
    fun recentRuns(limit: Int): List<SyncRunSummary>

    @Query("DELETE FROM pending_op WHERE id IN (:ids)")
    fun deleteOps(ids: List<Long>)

    @Query("UPDATE pending_op SET nextAttemptAt = 0, paused = 0 WHERE id IN (:ids)")
    fun retryOps(ids: List<Long>)

    @Query("SELECT MAX(runId) FROM sync_log WHERE undone = 0")
    fun latestRunId(): Long?

    @Query("UPDATE sync_log SET undone = 1 WHERE id IN (:ids)")
    fun markUndone(ids: List<Long>)

    @Query("DELETE FROM sync_log WHERE time < :cutoff")
    fun deleteLogOlderThan(cutoff: Long): Int

    // Playlists
    @Insert
    fun insertPlaylist(row: LocalPlaylistRow): Long

    @Query("SELECT * FROM local_playlist ORDER BY name COLLATE NOCASE")
    fun playlists(): List<LocalPlaylistRow>

    @Query("SELECT * FROM local_playlist WHERE id = :id")
    fun playlist(id: Long): LocalPlaylistRow?

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun putPlaylistItems(rows: List<LocalPlaylistItemRow>)

    @Query("SELECT * FROM local_playlist_item WHERE playlistId = :id ORDER BY position")
    fun playlistItems(id: Long): List<LocalPlaylistItemRow>

    @Query("DELETE FROM local_playlist_item WHERE playlistId = :id")
    fun clearPlaylistItems(id: Long)

    @Query("UPDATE local_playlist SET name = :name, updatedAt = :now WHERE id = :id")
    fun renamePlaylist(id: Long, name: String, now: Long)

    @Query("DELETE FROM local_playlist WHERE id = :id")
    fun deletePlaylist(id: Long)

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun upsertPlaylistLink(row: PlaylistLinkRow)

    @Query("SELECT * FROM playlist_link WHERE localId = :localId")
    fun playlistLinks(localId: Long): List<PlaylistLinkRow>

    @Insert
    fun insertPlaylistBackup(row: PlaylistBackupRow): Long

    @Query(
        "SELECT * FROM playlist_backup WHERE serverId = :serverId AND remoteId = :remoteId " +
            "ORDER BY takenAt DESC"
    )
    fun playlistBackups(serverId: Int, remoteId: String): List<PlaylistBackupRow>

    @Query("DELETE FROM playlist_backup WHERE id IN (:ids)")
    fun deletePlaylistBackups(ids: List<Long>)

    // File tags
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun upsertFileTag(row: FileTagRow)

    @Query("SELECT * FROM file_tag WHERE path = :path")
    fun fileTag(path: String): FileTagRow?

    @Query("SELECT * FROM file_tag WHERE path IN (:paths)")
    fun fileTags(paths: List<String>): List<FileTagRow>

    // Listening history
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun putPlay(row: PlayRow)

    @Query("SELECT * FROM play WHERE startedAt >= :since ORDER BY startedAt DESC")
    fun playsSince(since: Long): Flow<List<PlayRow>>

    @Query("SELECT * FROM play ORDER BY startedAt")
    fun allPlays(): List<PlayRow>

    @Query(
        "SELECT trackKey, COUNT(*) AS plays, MAX(startedAt) AS lastAt FROM play " +
            "WHERE startedAt >= :since GROUP BY trackKey"
    )
    fun playCounts(since: Long): List<PlayCount>

    @Query("DELETE FROM play")
    fun clearPlays()

    @Insert(onConflict = OnConflictStrategy.IGNORE)
    fun putPlays(rows: List<PlayRow>)

    @Query("DELETE FROM play WHERE startedAt IN (:starts) AND serverId = :serverId")
    fun deletePlays(starts: List<Long>, serverId: Int)

    // Likes and dislikes
    @Query("SELECT * FROM taste")
    fun tasteRows(): Flow<List<TasteRow>>

    @Query("SELECT * FROM taste")
    fun allTaste(): List<TasteRow>

    @Query("SELECT * FROM taste WHERE songKey = :key")
    fun tasteOf(key: String): List<TasteRow>

    @Query("SELECT * FROM taste WHERE serverId = :serverId")
    fun tasteOfServer(serverId: Int): List<TasteRow>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun putTaste(row: TasteRow)

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun putTastes(rows: List<TasteRow>)

    @Query("DELETE FROM taste WHERE serverId = :serverId AND songId = :songId")
    fun deleteTaste(serverId: Int, songId: String)

    @Query("DELETE FROM taste WHERE serverId = :serverId")
    fun deleteTasteOfServer(serverId: Int)

    @Transaction
    fun replaceTaste(serverId: Int, rows: List<TasteRow>) {
        deleteTasteOfServer(serverId)
        putTastes(rows)
    }
}
