package org.moire.ultrasonic.data

import androidx.room.Dao
import androidx.room.Entity
import androidx.room.Query
import androidx.room.Transaction
import org.moire.ultrasonic.domain.Track

@Dao
@Entity(tableName = "tracks")
@Suppress("TooManyFunctions") // one DAO per table: the track queries belong together
interface TrackDao : GenericDao<Track> {
    /**
     * Clear the whole database
     */
    @Query("DELETE FROM tracks")
    fun clear()

    /**
     * Get all tracks
     */
    @Query("SELECT * FROM tracks")
    fun get(): List<Track>

    /** Songs this database has seen with a rating of the user (cheap: no network, no crawl). */
    @Query("SELECT * FROM tracks WHERE userRating IS NOT NULL AND userRating > 0 LIMIT :limit")
    fun rated(limit: Int): List<Track>

    @Query("SELECT * FROM tracks WHERE id = :id AND serverId = :serverId LIMIT 1")
    fun byRef(serverId: Int, id: String): Track?

    /**
     * Get tracks by album
     */
    @Query("SELECT * FROM tracks WHERE albumId LIKE :id")
    fun byAlbum(id: String): List<Track>

    /**
     * Get tracks by their containing music directory.
     */
    @Query("SELECT * FROM tracks WHERE parent LIKE :id")
    fun byParent(id: String): List<Track>

    @Query("DELETE FROM tracks WHERE albumId = :id AND serverId = :serverId")
    fun clearAlbum(serverId: Int, id: String)

    @Query("DELETE FROM tracks WHERE parent = :id AND serverId = :serverId")
    fun clearParent(serverId: Int, id: String)

    @Transaction
    fun replaceAlbum(serverId: Int, id: String, tracks: List<Track>) {
        clearAlbum(serverId, id)
        upsert(tracks)
    }

    @Transaction
    fun replaceParent(serverId: Int, id: String, tracks: List<Track>) {
        clearParent(serverId, id)
        upsert(tracks)
    }

    /**
     * Get tracks by artist
     */
    @Query("SELECT * FROM tracks WHERE artistId LIKE :id")
    fun byArtist(id: String): List<Track>

    /**
     * Get tracks by genre
     */
    @Query("SELECT * FROM tracks WHERE genre LIKE :id ORDER BY title ASC LIMIT :offset,:size")
    fun byGenre(id: String, size: Int, offset: Int = 0): List<Track>

    @Query("SELECT * FROM tracks ORDER BY title COLLATE NOCASE, id LIMIT :size OFFSET :offset")
    fun page(size: Int, offset: Int): List<Track>

    /** Track rows per album, to see which mirrored albums are incomplete. */
    @Query("SELECT albumId, COUNT(*) AS count FROM tracks WHERE albumId IN (:ids) GROUP BY albumId")
    fun countsByAlbum(ids: List<String>): List<AlbumTrackCount>

    @Query("DELETE FROM tracks WHERE albumId IN (:ids)")
    fun deleteByAlbums(ids: List<String>)

    @Query(
        "SELECT * FROM tracks WHERE title LIKE '%' || :query || '%' " +
            "OR artist LIKE '%' || :query || '%' OR album LIKE '%' || :query || '%' " +
            "ORDER BY title COLLATE NOCASE LIMIT :limit"
    )
    fun search(query: String, limit: Int): List<Track>

    @Query("SELECT * FROM tracks WHERE id IN (:ids)")
    fun byIds(ids: List<String>): List<Track>

    /** Songs the server reported as rated, starred or played: the rating sync's view of it. */
    @Query("SELECT * FROM tracks WHERE starred = 1 OR userRating > 0 OR playCount > 0")
    fun withUserData(): List<Track>

    /** After the server accepted a rating: keeps the mirror equal to what the server holds. */
    @Query("UPDATE tracks SET userRating = :rating WHERE id = :id")
    fun setUserRating(id: String, rating: Int?)

    @Query("UPDATE tracks SET starred = :starred WHERE id = :id")
    fun setStarred(id: String, starred: Boolean)
}

data class AlbumTrackCount(val albumId: String?, val count: Int)
