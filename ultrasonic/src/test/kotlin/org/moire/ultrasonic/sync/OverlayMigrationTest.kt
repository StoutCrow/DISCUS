package org.moire.ultrasonic.sync

import android.content.Context
import android.database.sqlite.SQLiteDatabase
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import java.io.File
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.overlay.OverlayDatabase
import org.robolectric.RobolectricTestRunner

/** The overlay holds the user's ratings: an update must never lose them. */
@RunWith(RobolectricTestRunner::class)
class OverlayMigrationTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val name = "migration-test"

    @Test
    fun `ratings survive the update that adds the listening history`() {
        createVersion1()
        val db = Room.databaseBuilder(context, OverlayDatabase::class.java, name)
            .allowMainThreadQueries().build()
        try {
            val state = db.overlayDao().state("band|album|song")
            assertEquals(5, state?.rating)
            assertEquals(12, state?.playCount)
            assertEquals(0, runBlocking { db.overlayDao().playsSince(0).first() }.size)
            assertEquals(0, db.overlayDao().allTaste().size)
        } finally {
            db.close()
            context.deleteDatabase(name)
        }
    }

    private fun createVersion1() {
        val folder = OverlayDatabase::class.java.name
        val file = listOf("schemas", "ultrasonic/schemas").map { File(it, "$folder/1.json") }
            .first { it.exists() }
        val schema = JSONObject(file.readText()).getJSONObject("database")
        val path = context.getDatabasePath(name).apply { parentFile?.mkdirs() }
        SQLiteDatabase.openOrCreateDatabase(path, null).use { db ->
            schema.getJSONArray("entities").objects().forEach { table ->
                val tableName = table.getString("tableName")
                fun run(sql: String) = db.execSQL(sql.replace("\${TABLE_NAME}", tableName))
                run(table.getString("createSql"))
                table.optJSONArray("indices")?.objects()
                    ?.forEach { run(it.getString("createSql")) }
            }
            val setup = schema.getJSONArray("setupQueries")
            repeat(setup.length()) { db.execSQL(setup.getString(it)) }
            db.execSQL(
                "INSERT INTO user_track_state (trackKey, rating, starred, playCount) " +
                    "VALUES ('band|album|song', 5, 1, 12)"
            )
            db.version = 1
        }
    }

    private fun JSONArray.objects() = (0 until length()).map(::getJSONObject)
}
