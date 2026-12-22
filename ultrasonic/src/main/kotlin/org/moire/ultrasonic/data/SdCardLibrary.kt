/*
 * SdCardLibrary.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data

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
import androidx.room.migration.Migration
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.domain.Track

/**
 * One row per music file found on the SD card by [org.moire.ultrasonic.util.SdCardLibraryScanner].
 * This is a catalog of files the user already has on their SD card, independent from
 * [LocalMediaCatalogEntry] (which indexes files *this app downloaded*): a file only ever
 * appears here, never in both tables.
 */
@Entity(
    tableName = "sd_card_catalog",
    indices = [
        Index(value = ["artistSort", "albumSort", "titleSort"]),
        Index(value = ["genreSort"]),
        // Not unique: an existing catalog may hold duplicate paths and a failed migration would crash.
        Index(value = ["path"]),
        Index(value = ["albumSort"]),
        Index(value = ["trackKey"]),
        Index(value = ["volumeName", "dateModified"])
    ]
)
data class SdCardTrackEntry(
    @PrimaryKey val mediaStoreId: Long,
    val volumeName: String,
    val path: String,
    val title: String?,
    val artist: String?,
    val album: String?,
    val genre: String?,
    val trackNumber: Int?,
    val discNumber: Int?,
    val duration: Int?,
    val size: Long?,
    val artistSort: String = artist.normalized(),
    val albumSort: String = album.normalized(),
    val titleSort: String = title.normalized(),
    val genreSort: String = genre.normalized(),
    val lastScannedAt: Long = System.currentTimeMillis(),
    /** MediaStore DATE_MODIFIED (seconds): a changed value means the tags must be read again. */
    @ColumnInfo(defaultValue = "0") val dateModified: Long = 0,
    /** Provisional key made from the tags (see TrackKeys); the overlay resolver gives the final one. */
    val trackKey: String? = null
)

/** Key used to group and match artist, album and title names across sources. */
fun sortKey(value: String?): String = value.orEmpty().trim().lowercase()

private fun String?.normalized(): String = sortKey(this)

/**
 * The id namespace used for SD-card tracks, so it can never collide with a real server's
 * track id or with [ActiveServerProvider.OFFLINE_DB_ID].
 */
private const val LOCAL_SD_ID_PREFIX = "local-sd:"

/** True for the id of a track from the SD-card catalog (as opposed to a server track id). */
fun isSdTrackId(id: String?): Boolean = id != null && id.startsWith(LOCAL_SD_ID_PREFIX)

/** The MediaStore id inside an SD-card track id, or null if [id] isn't one. */
fun sdMediaStoreId(id: String?): Long? =
    if (isSdTrackId(id)) id!!.substringAfterLast(':').toLongOrNull() else null

/**
 * Cover art ids of SD-card entries carry the file path, so the image loader can find the
 * embedded picture or the folder image without asking the server.
 */
private const val SD_COVER_PREFIX = "sd-file:"

fun sdCoverId(path: String?): String? = path?.let { SD_COVER_PREFIX + it }

fun isSdCoverId(id: String?): Boolean = id != null && id.startsWith(SD_COVER_PREFIX)

fun sdCoverPath(id: String): String = id.removePrefix(SD_COVER_PREFIX)

fun SdCardTrackEntry.toTrack(): Track = Track(
    id = "$LOCAL_SD_ID_PREFIX$volumeName:$mediaStoreId",
    title = title,
    artist = artist,
    album = album,
    genre = genre,
    track = trackNumber,
    discNumber = discNumber,
    duration = duration,
    size = size,
    path = path,
    suffix = path.substringAfterLast('.', ""),
    coverArt = sdCoverId(path)
)

/** A file path with the modification time MediaStore reported. */
data class PathStamp(val path: String, val dateModified: Long)

/** One artist as seen by browsing: tracks grouped on the normalized artist name. */
data class SdArtistRow(
    val name: String?,
    val sort: String,
    val albumCount: Long,
    val samplePath: String? = null
)

/** One album as seen by browsing: tracks grouped on normalized artist and album name. */
data class SdAlbumRow(
    val album: String?,
    val albumSort: String,
    val artist: String?,
    val artistSort: String,
    val songCount: Long,
    val duration: Long?,
    val samplePath: String? = null
)

@Suppress("TooManyFunctions") // one DAO per database: the catalog queries belong together
@Dao
interface SdCardLibraryDao {
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    fun upsertAll(entries: List<SdCardTrackEntry>)

    @Query("SELECT * FROM sd_card_catalog ORDER BY artistSort, albumSort, discNumber, trackNumber")
    fun all(): List<SdCardTrackEntry>

    @Query(
        "SELECT * FROM sd_card_catalog WHERE " +
            "titleSort LIKE '%' || :query || '%' OR " +
            "artistSort LIKE '%' || :query || '%' OR " +
            "albumSort LIKE '%' || :query || '%' " +
            "ORDER BY artistSort, albumSort, titleSort"
    )
    fun search(query: String): List<SdCardTrackEntry>

    @Query(
        "SELECT MIN(artist) AS name, artistSort AS sort, " +
            "COUNT(DISTINCT albumSort) AS albumCount, MIN(path) AS samplePath " +
            "FROM sd_card_catalog GROUP BY artistSort ORDER BY artistSort"
    )
    fun artists(): List<SdArtistRow>

    @Query(
        "SELECT MIN(album) AS album, albumSort, MIN(artist) AS artist, artistSort, " +
            "COUNT(*) AS songCount, SUM(duration) AS duration, MIN(path) AS samplePath " +
            "FROM sd_card_catalog " +
            "GROUP BY artistSort, albumSort ORDER BY artistSort, albumSort"
    )
    fun albums(): List<SdAlbumRow>

    @Query(
        "SELECT MIN(album) AS album, albumSort, MIN(artist) AS artist, artistSort, " +
            "COUNT(*) AS songCount, SUM(duration) AS duration, MIN(path) AS samplePath " +
            "FROM sd_card_catalog " +
            "WHERE artistSort = :artistSort GROUP BY albumSort ORDER BY albumSort"
    )
    fun albumsOfArtist(artistSort: String): List<SdAlbumRow>

    /** Albums, the most recently scanned first (the catalog keeps no "date added"). */
    @Query(
        "SELECT MIN(album) AS album, albumSort, MIN(artist) AS artist, artistSort, " +
            "COUNT(*) AS songCount, SUM(duration) AS duration, MIN(path) AS samplePath " +
            "FROM sd_card_catalog GROUP BY artistSort, albumSort " +
            "ORDER BY MAX(lastScannedAt) DESC, artistSort, albumSort"
    )
    fun albumsNewestFirst(): List<SdAlbumRow>

    /** Albums that have at least one track of the genre. */
    @Query(
        "SELECT MIN(album) AS album, albumSort, MIN(artist) AS artist, artistSort, " +
            "COUNT(*) AS songCount, SUM(duration) AS duration, MIN(path) AS samplePath " +
            "FROM sd_card_catalog WHERE genreSort = :genreSort " +
            "GROUP BY artistSort, albumSort ORDER BY artistSort, albumSort"
    )
    fun albumsOfGenre(genreSort: String): List<SdAlbumRow>

    /** Genres of the scanned files, one spelling per normalised genre. */
    @Query(
        "SELECT MIN(genre) FROM sd_card_catalog " +
            "WHERE genre IS NOT NULL AND genre != '' GROUP BY genreSort ORDER BY genreSort"
    )
    fun genres(): List<String>

    /** Every track of an album name, whoever the artist is; the caller filters by artist. */
    @Query(
        "SELECT * FROM sd_card_catalog WHERE albumSort = :albumSort " +
            "ORDER BY discNumber, trackNumber, titleSort"
    )
    fun tracksByAlbumName(albumSort: String): List<SdCardTrackEntry>

    @Query(
        "SELECT * FROM sd_card_catalog WHERE genreSort = :genreSort " +
            "ORDER BY artistSort, albumSort, discNumber, trackNumber LIMIT :limit"
    )
    fun tracksOfGenre(genreSort: String, limit: Int): List<SdCardTrackEntry>

    @Query("SELECT * FROM sd_card_catalog ORDER BY RANDOM() LIMIT :limit")
    fun randomTracks(limit: Int): List<SdCardTrackEntry>

    @Query("SELECT * FROM sd_card_catalog WHERE mediaStoreId IN (:ids)")
    fun tracksByMediaStoreIds(ids: List<Long>): List<SdCardTrackEntry>

    @Query(
        "SELECT * FROM sd_card_catalog WHERE artistSort = :artistSort AND albumSort = :albumSort " +
            "ORDER BY discNumber, trackNumber, titleSort"
    )
    fun tracksOfAlbum(artistSort: String, albumSort: String): List<SdCardTrackEntry>

    @Query("SELECT * FROM sd_card_catalog WHERE path IN (:paths)")
    fun tracksByPaths(paths: List<String>): List<SdCardTrackEntry>

    @Query(
        "SELECT * FROM sd_card_catalog WHERE artistSort = :artistSort ORDER BY RANDOM() LIMIT :limit"
    )
    fun randomTracksOfArtist(artistSort: String, limit: Int): List<SdCardTrackEntry>

    /**
     * Keyset page in browse order: the rows after (artistSort, albumSort, titleSort, mediaStoreId).
     * Constant cost per page, unlike OFFSET, and it uses the (artistSort, albumSort, titleSort) index.
     */
    @Query(
        "SELECT * FROM sd_card_catalog WHERE artistSort > :artist OR " +
            "(artistSort = :artist AND albumSort > :album) OR " +
            "(artistSort = :artist AND albumSort = :album AND titleSort > :title) OR " +
            "(artistSort = :artist AND albumSort = :album AND titleSort = :title " +
            "AND mediaStoreId > :id) " +
            "ORDER BY artistSort, albumSort, titleSort, mediaStoreId LIMIT :limit"
    )
    fun pageAfter(
        artist: String,
        album: String,
        title: String,
        id: Long,
        limit: Int
    ): List<SdCardTrackEntry>

    /** Rows whose file changed since the tags were read: (path, dateModified) pairs of one volume. */
    @Query("SELECT path, dateModified FROM sd_card_catalog WHERE volumeName = :volumeName")
    fun pathStamps(volumeName: String): List<PathStamp>

    @Query("SELECT DISTINCT volumeName FROM sd_card_catalog")
    fun volumeNames(): List<String>

    @Query("SELECT COUNT(*) FROM sd_card_catalog")
    fun count(): Int

    @Query("DELETE FROM sd_card_catalog WHERE volumeName = :volumeName")
    fun deleteForVolume(volumeName: String)

    // Deletes rows from a prior scan of this volume that weren't touched by the scan that
    // just finished (identified by cutoff, not by a NOT IN id list: SQLite caps bound
    // variables at 999 on API < 31, which a large library would exceed).
    @Query(
        "DELETE FROM sd_card_catalog WHERE volumeName = :volumeName AND lastScannedAt < :scanStartedAt"
    )
    fun deleteStaleForVolume(volumeName: String, scanStartedAt: Long)
}

@Database(entities = [SdCardTrackEntry::class], exportSchema = true, version = 2)
abstract class SdCardLibraryDatabase : RoomDatabase() {
    abstract fun sdCardLibraryDao(): SdCardLibraryDao

    companion object {
        private const val DB_NAME = "sd-card-library"

        @Volatile
        private var instance: SdCardLibraryDatabase? = null

        fun getInstance(): SdCardLibraryDatabase = instance ?: synchronized(this) {
            instance ?: Room.databaseBuilder(
                UApp.applicationContext(),
                SdCardLibraryDatabase::class.java,
                DB_NAME
            ).addMigrations(SD_MIGRATION_1_2)
                // Last resort only: the catalog is rebuildable, but a real migration is tested.
                .fallbackToDestructiveMigration(dropAllTables = true)
                .build().also { instance = it }
        }
    }
}

/** 1 to 2: change stamp and provisional key columns, plus the indexes the queries need. */
val SD_MIGRATION_1_2: Migration = object : Migration(1, 2) {
    override fun migrate(db: androidx.sqlite.db.SupportSQLiteDatabase) {
        db.execSQL(
            "ALTER TABLE `sd_card_catalog` ADD COLUMN `dateModified` INTEGER NOT NULL DEFAULT 0"
        )
        db.execSQL("ALTER TABLE `sd_card_catalog` ADD COLUMN `trackKey` TEXT")
        db.execSQL(
            "CREATE INDEX IF NOT EXISTS `index_sd_card_catalog_path` ON `sd_card_catalog` (`path`)"
        )
        db.execSQL(
            "CREATE INDEX IF NOT EXISTS `index_sd_card_catalog_albumSort` ON `sd_card_catalog` (`albumSort`)"
        )
        db.execSQL(
            "CREATE INDEX IF NOT EXISTS `index_sd_card_catalog_trackKey` ON `sd_card_catalog` (`trackKey`)"
        )
        db.execSQL(
            "CREATE INDEX IF NOT EXISTS `index_sd_card_catalog_volumeName_dateModified` " +
                "ON `sd_card_catalog` (`volumeName`, `dateModified`)"
        )
    }
}
