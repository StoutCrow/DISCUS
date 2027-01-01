package org.moire.ultrasonic.sync

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.SdCardLibraryDatabase
import org.moire.ultrasonic.data.SdCardTrackEntry
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class LocalStarsMigrationTest {
    private lateinit var f: OverlayFixture
    private lateinit var sd: SdCardLibraryDatabase

    private class Legacy(val set: MutableSet<String>) : LegacyStars {
        override fun ids() = set.toSet()

        override fun remove(id: String) {
            set -= id
        }
    }

    @Before
    fun setUp() {
        f = OverlayFixture()
        sd = Room.inMemoryDatabaseBuilder(
            ApplicationProvider.getApplicationContext(),
            SdCardLibraryDatabase::class.java
        ).allowMainThreadQueries().build()
    }

    @After
    fun tearDown() {
        f.close()
        sd.close()
    }

    private fun entry(id: Long, title: String) = SdCardTrackEntry(
        mediaStoreId = id, volumeName = "ABCD-1234", path = "/storage/ABCD-1234/Music/$title.mp3",
        title = title, artist = "Band", album = "Alb", genre = null, trackNumber = 1,
        discNumber = 1,
        duration = 200, size = 1
    )

    @Test
    fun `stars move to the overlay by song and survive a re-index with new ids`() {
        sd.sdCardLibraryDao().upsertAll(listOf(entry(11, "One"), entry(12, "Two")))
        val legacy =
            Legacy(mutableSetOf("local-sd:ABCD-1234:11", "local-sd:ABCD-1234:999", "12345"))
        val migration =
            LocalStarsMigration(legacy, sd.sdCardLibraryDao(), f.dao, f.resolver, f.clock)

        migration.run(removeMigrated = true) shouldBeEqualTo 1
        // the resolved one is gone from the old store, the unresolved one and the server id stay
        legacy.ids() shouldBeEqualTo setOf("local-sd:ABCD-1234:999", "12345")

        // card re-indexed: the file has another MediaStore id; the star is still found by path
        sd.sdCardLibraryDao().deleteForVolume("ABCD-1234")
        sd.sdCardLibraryDao().upsertAll(listOf(entry(500, "One")))
        val ref =
            SongRef(
                song(title = "One", duration = 200, album = "Alb", artist = "Band"),
                TrackSource.sd("ABCD-1234", "/storage/ABCD-1234/Music/One.mp3")
            )
        f.ratings.stateOf(ref)!!.starred.shouldBeTrue()
    }

    @Test
    fun `without removal the old store is kept as is and a second run changes nothing`() {
        sd.sdCardLibraryDao().upsertAll(listOf(entry(11, "One")))
        val legacy = Legacy(mutableSetOf("local-sd:ABCD-1234:11"))
        val migration =
            LocalStarsMigration(legacy, sd.sdCardLibraryDao(), f.dao, f.resolver, f.clock)
        migration.run() shouldBeEqualTo 1
        migration.run() shouldBeEqualTo 1
        legacy.ids().size shouldBeEqualTo 1
        f.dao.starredStates().size shouldBeEqualTo 1
    }
}
