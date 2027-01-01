package org.moire.ultrasonic.data

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SdCatalogPagingTest {
    private lateinit var db: SdCardLibraryDatabase

    @Before
    fun setUp() {
        db =
            Room.inMemoryDatabaseBuilder(
                ApplicationProvider.getApplicationContext(),
                SdCardLibraryDatabase::class.java
            )
                .allowMainThreadQueries().build()
    }

    @After
    fun tearDown() = db.close()

    @Test
    fun `keyset pages cover every row once in browse order, including equal sort keys`() {
        val rows = (1L..25L).map {
            SdCardTrackEntry(
                mediaStoreId = it, volumeName = "v", path = "/p$it.mp3", title = "T${it % 3}",
                artist = "A${it % 2}",
                album = "B${it % 4}", genre = null, trackNumber = null, discNumber = null,
                duration = 1, size = 1
            )
        }
        db.sdCardLibraryDao().upsertAll(rows)
        val seen = ArrayList<Long>()
        var last =
            SdCardTrackEntry(0, "", "", null, "", "", null, null, null, null, null, "", "", "", "")
        while (true) {
            val page = db.sdCardLibraryDao().pageAfter(
                last.artistSort,
                last.albumSort,
                last.titleSort,
                last.mediaStoreId,
                7
            )
            if (page.isEmpty()) break
            seen += page.map { it.mediaStoreId }
            last = page.last()
        }
        seen.size shouldBeEqualTo 25
        seen.toSet().size shouldBeEqualTo 25
        val expected = rows.sortedWith(
            compareBy({
                it.artistSort
            }, { it.albumSort }, { it.titleSort }, { it.mediaStoreId })
        ).map { it.mediaStoreId }
        seen shouldBeEqualTo expected
        db.sdCardLibraryDao().volumeNames() shouldBeEqualTo listOf("v")
    }
}
