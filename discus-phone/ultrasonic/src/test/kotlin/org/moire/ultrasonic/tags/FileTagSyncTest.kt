package org.moire.ultrasonic.tags

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.PathStamp
import org.moire.ultrasonic.data.SdCardLibraryDatabase
import org.moire.ultrasonic.data.SdCardTrackEntry
import org.moire.ultrasonic.data.overlay.UserTrackState
import org.moire.ultrasonic.sync.OverlayFixture
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class FileTagSyncTest {
    private lateinit var f: OverlayFixture
    private lateinit var sdDb: SdCardLibraryDatabase
    private val reads = ArrayList<String>()
    private var tags: (SdCardTrackEntry) -> FileTagValues? = { FileTagValues() }

    @Before
    fun setUp() {
        f = OverlayFixture()
        sdDb = Room.inMemoryDatabaseBuilder(
            ApplicationProvider.getApplicationContext(),
            SdCardLibraryDatabase::class.java
        ).allowMainThreadQueries().build()
        reads.clear()
    }

    @After
    fun tearDown() {
        f.close()
        sdDb.close()
    }

    private fun entry(id: Long, title: String, modified: Long) = SdCardTrackEntry(
        mediaStoreId = id, volumeName = "ABCD-1234", path = "/storage/ABCD-1234/Music/$title.mp3",
        title = title, artist = "Band", album = "Alb", genre = null, trackNumber = 1,
        discNumber = 1,
        duration = 200, size = 1000, dateModified = modified
    )

    private fun sync() = FileTagSync(sdDb.sdCardLibraryDao(), f.dao, {
        reads += it.path
        tags(it)
    }, f.resolver, f.clock)

    @Test
    fun `new files are read once, unchanged files are not read again, changed ones are`() {
        sdDb.sdCardLibraryDao().upsertAll(listOf(entry(1, "One", 10), entry(2, "Two", 10)))
        var result = sync().run("ABCD-1234")
        result.read shouldBeEqualTo 2
        reads.size shouldBeEqualTo 2
        reads.clear()
        result = sync().run("ABCD-1234")
        result.read shouldBeEqualTo 0
        result.unchanged shouldBeEqualTo 2
        reads.size shouldBeEqualTo 0
        // one file is changed on the card
        sdDb.sdCardLibraryDao().upsertAll(listOf(entry(2, "Two", 99)))
        sync().run("ABCD-1234").read shouldBeEqualTo 1
        reads shouldBeEqualTo listOf("/storage/ABCD-1234/Music/Two.mp3")
    }

    @Test
    fun `a file rating is imported into an unrated song only, and only once`() {
        sdDb.sdCardLibraryDao().upsertAll(listOf(entry(1, "One", 10), entry(2, "Two", 10)))
        tags = { FileTagValues(rating = if (it.title == "One") 4 else 2, playCount = 7) }
        val rated = f.ratings.setRating(
            org.moire.ultrasonic.sync.SongRef(
                org.moire.ultrasonic.sync.TrackIdentity("Band", "Alb", "Two", 200),
                org.moire.ultrasonic.sync.TrackSource.sd(
                    "ABCD-1234",
                    "/storage/ABCD-1234/Music/Two.mp3"
                )
            ),
            5
        ) as org.moire.ultrasonic.sync.SubmitResult.Saved
        val result = sync().run("ABCD-1234")
        result.ratingsImported shouldBeEqualTo 1
        f.dao.state(rated.key.value)!!.rating shouldBeEqualTo 5 // the app's rating is kept
        val one = f.dao.link("SD", "ABCD-1234", "/storage/ABCD-1234/Music/One.mp3")!!.trackKey
        f.dao.state(one)!!.rating shouldBeEqualTo 4
        f.dao.state(one)!!.playCount shouldBeEqualTo 7
        // the user clears the rating in the app; the file did not change: it is not imported again
        f.dao.upsertState(f.dao.state(one)!!.copy(rating = null))
        sdDb.sdCardLibraryDao().upsertAll(listOf(entry(1, "One", 20))) // touched but same tags
        sync().run("ABCD-1234").ratingsImported shouldBeEqualTo 0
        f.dao.state(one)!!.rating.shouldBeNull()
        // play count: the file now says 9 (2 more plays elsewhere): added to ours
        tags = { FileTagValues(rating = 4, playCount = 9) }
        sdDb.sdCardLibraryDao().upsertAll(listOf(entry(1, "One", 30)))
        sync().run("ABCD-1234")
        f.dao.state(one)!!.playCount shouldBeEqualTo 9
    }

    @Test
    fun `unreadable files are marked and retried only after they change`() {
        sdDb.sdCardLibraryDao().upsertAll(listOf(entry(1, "Bad", 10)))
        tags = { null }
        sync().run("ABCD-1234").errors shouldBeEqualTo 1
        reads.clear()
        sync().run("ABCD-1234").errors shouldBeEqualTo 0
        reads.size shouldBeEqualTo 0
        f.dao.fileTag("/storage/ABCD-1234/Music/Bad.mp3")!!.tagStatus shouldBeEqualTo 1
    }

    @Test
    fun `a run can be stopped and continued`() {
        sdDb.sdCardLibraryDao().upsertAll((1L..5L).map { entry(it, "T$it", 10) })
        val first = sync().run("ABCD-1234", limit = 2)
        first.read shouldBeEqualTo 2
        first.more.shouldBeTrue()
        val rest = sync().run("ABCD-1234")
        rest.read shouldBeEqualTo 3
    }

    @Test
    fun `diff finds new and modified paths`() {
        val stamps = listOf(PathStamp("a", 1), PathStamp("b", 2), PathStamp("c", 3))
        IncrementalDiff.changed(stamps, mapOf("a" to 1L, "b" to 9L)).map { it.path } shouldBeEqualTo
            listOf("b", "c")
        UserTrackState("k").starred shouldBeEqualTo false
    }
}
