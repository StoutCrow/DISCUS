/*
 * MirrorPlaylists.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data

import androidx.room.Dao
import androidx.room.Entity
import androidx.room.Index
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.PrimaryKey
import androidx.room.Query
import androidx.room.Transaction
import org.moire.ultrasonic.domain.Playlist

/**
 * A server playlist as the library mirror last saw it (or as the device edited it, while the
 * change waits in the outbox). The songs live in `tracks`; [MirrorPlaylistTrack] keeps the order.
 */
@Entity(tableName = "mirror_playlists")
data class MirrorPlaylist(
    @PrimaryKey val id: String,
    val name: String,
    val owner: String = "",
    val comment: String = "",
    val songCount: Int = 0,
    val created: String = "",
    /** The server's change stamp (ms) when it sent one; "" otherwise. */
    val changed: String = "",
    val public: Boolean? = null
) {
    fun toPlaylist() =
        Playlist(id, name, owner, comment, songCount.toString(), created, public, changed)

    companion object {
        fun of(p: Playlist) = MirrorPlaylist(
            p.id,
            p.name,
            p.owner,
            p.comment,
            p.songCount.toIntOrNull() ?: 0,
            p.created,
            p.changed,
            p.public
        )
    }
}

@Entity(
    tableName = "mirror_playlist_tracks",
    primaryKeys = ["playlistId", "position"],
    indices = [Index("trackId")]
)
data class MirrorPlaylistTrack(val playlistId: String, val position: Int, val trackId: String)

@Dao
interface MirrorPlaylistDao {
    @Query("SELECT * FROM mirror_playlists ORDER BY name COLLATE NOCASE")
    fun playlists(): List<MirrorPlaylist>

    @Query("SELECT * FROM mirror_playlists WHERE id = :id")
    fun playlist(id: String): MirrorPlaylist?

    @Query("SELECT trackId FROM mirror_playlist_tracks WHERE playlistId = :id ORDER BY position")
    fun trackIds(id: String): List<String>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun putPlaylist(row: MirrorPlaylist)

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun putTracks(rows: List<MirrorPlaylistTrack>)

    @Query("DELETE FROM mirror_playlist_tracks WHERE playlistId = :id")
    fun clearTracks(id: String)

    @Query("DELETE FROM mirror_playlists WHERE id = :id")
    fun deletePlaylistRow(id: String)

    @Transaction
    fun replace(row: MirrorPlaylist, trackIds: List<String>) {
        putPlaylist(row.copy(songCount = trackIds.size))
        clearTracks(row.id)
        putTracks(trackIds.mapIndexed { i, t -> MirrorPlaylistTrack(row.id, i, t) })
    }

    @Transaction
    fun delete(id: String) {
        clearTracks(id)
        deletePlaylistRow(id)
    }

    /** A playlist made on the device got its server id: move the rows over. */
    @Transaction
    fun rename(oldId: String, newId: String) {
        val row = playlist(oldId) ?: return
        val ids = trackIds(oldId)
        delete(oldId)
        replace(row.copy(id = newId), ids)
    }
}
