package org.moire.ultrasonic.data

import android.content.Context
import android.database.sqlite.SQLiteDatabase
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.sqlite.db.SupportSQLiteDatabase
import androidx.test.core.app.ApplicationProvider
import java.io.File
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.json.JSONObject
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/**
 * Builds an old database from the exported Room schema JSON of that version, seeds rows, then
 * opens it through Room at the new version: Room runs the migration and validates the result
 * against the new schema, so a wrong ALTER or default fails here and not on a user's phone.
 */
@RunWith(RobolectricTestRunner::class)
class DatabaseMigrationsTest {
    private val context: Context = ApplicationProvider.getApplicationContext()

    private fun schemaFile(db: String, version: Int) =
        File("schemas/org.moire.ultrasonic.data.$db/$version.json")

    private fun createOld(name: String, db: String, version: Int, seed: (SQLiteDatabase) -> Unit) {
        val json = JSONObject(schemaFile(db, version).readText()).getJSONObject("database")
        context.getDatabasePath(name).parentFile?.mkdirs()
        val sqlite = SQLiteDatabase.openOrCreateDatabase(context.getDatabasePath(name), null)
        fun String.fix(table: String) = replace("\${TABLE_NAME}", table)
        val entities = json.getJSONArray("entities")
        for (i in 0 until entities.length()) {
            val e = entities.getJSONObject(i)
            val table = e.getString("tableName")
            sqlite.execSQL(e.getString("createSql").fix(table))
            val indices = e.optJSONArray("indices")
            for (j in 0 until (indices?.length() ?: 0)) {
                sqlite.execSQL(indices!!.getJSONObject(j).getString("createSql").fix(table))
            }
        }
        val setup = json.getJSONArray("setupQueries")
        for (i in 0 until setup.length()) sqlite.execSQL(setup.getString(i))
        seed(sqlite)
        sqlite.version = version
        sqlite.close()
    }

    private fun <T : RoomDatabase> openNew(
        name: String,
        type: Class<T>,
        vararg migrations: androidx.room.migration.Migration
    ): SupportSQLiteDatabase = Room.databaseBuilder(context, type, name)
        .addMigrations(*migrations).allowMainThreadQueries().build().openHelper.writableDatabase

    private fun SupportSQLiteDatabase.indexNames(table: String): Set<String> = query(
        "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = '$table'"
    ).use { c ->
        generateSequence { if (c.moveToNext()) c.getString(0) else null }.toSet()
    }

    @Test
    fun `sd catalog 1 to 2 keeps rows, tolerates duplicate paths, adds columns and indexes`() {
        createOld("sd-test", "SdCardLibraryDatabase", 1) { db ->
            for ((id, path) in listOf(1L to "/a.mp3", 2L to "/a.mp3", 3L to "/b.mp3")) {
                db.execSQL(
                    "INSERT INTO sd_card_catalog (mediaStoreId, volumeName, path, title, " +
                        "artist, album, genre, trackNumber, discNumber, duration, size, " +
                        "artistSort, albumSort, titleSort, genreSort, lastScannedAt) VALUES " +
                        "($id, 'vol', '$path', 'T$id', 'A', 'B', NULL, 1, 1, 100, 5, " +
                        "'a', 'b', 't$id', '', 7)"
                )
            }
        }
        val db = openNew("sd-test", SdCardLibraryDatabase::class.java, SD_MIGRATION_1_2)
        db.query("SELECT COUNT(*), MIN(dateModified), COUNT(trackKey) FROM sd_card_catalog").use {
            it.moveToFirst().shouldBeTrue()
            it.getInt(0) shouldBeEqualTo 3
            it.getLong(1) shouldBeEqualTo 0L
            it.getInt(2) shouldBeEqualTo 0
        }
        db.indexNames("sd_card_catalog").containsAll(
            setOf(
                "index_sd_card_catalog_path",
                "index_sd_card_catalog_albumSort",
                "index_sd_card_catalog_trackKey",
                "index_sd_card_catalog_volumeName_dateModified"
            )
        ).shouldBeTrue()
        db.close()
    }

    @Test
    fun `meta 5 to 6 keeps tracks and adds columns and indexes`() {
        createOld("meta-test", "MetaDatabase", 5) { db ->
            db.execSQL(
                "INSERT INTO tracks (id, serverId, isDirectory, isVideo, starred, closeness, " +
                    "bookmarkPosition, title) " +
                    "VALUES ('t1', 1, 0, 0, 1, 0, 0, 'Song')"
            )
        }
        val db = openNew("meta-test", MetaDatabase::class.java)
        db.query("SELECT title, starred, musicBrainzId, playCount, lastPlayed FROM tracks").use {
            it.moveToFirst().shouldBeTrue()
            it.getString(0) shouldBeEqualTo "Song"
            it.getInt(1) shouldBeEqualTo 1
            it.isNull(2).shouldBeTrue()
            it.isNull(3).shouldBeTrue()
        }
        db.indexNames("tracks").containsAll(
            setOf(
                "index_tracks_serverId_albumId",
                "index_tracks_serverId_parent",
                "index_tracks_serverId_artistId",
                "index_tracks_genre"
            )
        ).shouldBeTrue()
        db.close()
    }

    @Test
    fun `meta 6 to 7 keeps tracks and adds the playlist mirror tables`() {
        createOld("meta67-test", "MetaDatabase", 6) { db ->
            db.execSQL(
                "INSERT INTO tracks (id, serverId, isDirectory, isVideo, starred, closeness, " +
                    "bookmarkPosition, title) VALUES ('t1', 1, 0, 0, 0, 0, 0, 'Song')"
            )
        }
        val db = openNew("meta67-test", MetaDatabase::class.java)
        db.execSQL(
            "INSERT INTO mirror_playlists (id, name, owner, comment, songCount, created, changed) VALUES ('p', 'Mix', '', '', 1, '', '')"
        )
        db.execSQL(
            "INSERT INTO mirror_playlist_tracks (playlistId, position, trackId) VALUES ('p', 0, 't1')"
        )
        db.query("SELECT COUNT(*) FROM tracks JOIN mirror_playlist_tracks ON trackId = id").use {
            it.moveToFirst().shouldBeTrue()
            it.getInt(0) shouldBeEqualTo 1
        }
        db.close()
    }

    @Test
    fun `app 6 to 7 keeps servers and defaults sync off`() {
        createOld("app-test", "AppDatabase", 6) { db ->
            db.execSQL(
                "INSERT INTO ServerSetting (id, `index`, name, url, userName, password, " +
                    "jukeboxByDefault, " +
                    "allowSelfSignedCertificate, forcePlainTextPassword) " +
                    "VALUES (1, 0, 'srv', 'http://example.test', 'u', 'p', 0, 0, 0)"
            )
        }
        val db = openNew("app-test", AppDatabase::class.java, MIGRATION_6_7)
        db.query(
            "SELECT name, syncMode, isMaster, ratingSupport, serverType FROM ServerSetting"
        ).use {
            it.moveToFirst().shouldBeTrue()
            it.getString(0) shouldBeEqualTo "srv"
            it.getString(1) shouldBeEqualTo "OFF"
            it.getInt(2) shouldBeEqualTo 0
            it.isNull(3).shouldBeTrue()
            it.getString(4).shouldBeNull()
        }
        db.close()
    }
}
