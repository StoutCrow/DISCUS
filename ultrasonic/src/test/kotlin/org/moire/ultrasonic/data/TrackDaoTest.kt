package org.moire.ultrasonic.data

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class TrackDaoTest {
    private lateinit var database: MetaDatabase
    private lateinit var dao: TrackDao

    @Before
    fun setUp() {
        database = Room.inMemoryDatabaseBuilder(
            ApplicationProvider.getApplicationContext(),
            MetaDatabase::class.java
        ).allowMainThreadQueries().build()
        dao = database.trackDao()
    }

    @After
    fun tearDown() = database.close()

    @Test
    fun `replacing an album removes old tracks without touching other servers or albums`() {
        dao.upsert(
            listOf(
                Track(id = "old", serverId = 1, albumId = "album"),
                Track(id = "other-server", serverId = 2, albumId = "album"),
                Track(id = "other-album", serverId = 1, albumId = "other")
            )
        )

        dao.replaceAlbum(1, "album", listOf(Track(id = "new", serverId = 1, albumId = "album")))

        assertEquals(setOf("new", "other-server", "other-album"), dao.get().map { it.id }.toSet())
        dao.replaceAlbum(1, "album", emptyList())
        assertEquals(setOf("other-server", "other-album"), dao.get().map { it.id }.toSet())
    }

    @Test
    fun `replacing a directory removes old tracks without touching other directories`() {
        dao.upsert(
            listOf(
                Track(id = "old", serverId = 1, parent = "dir"),
                Track(id = "other", serverId = 1, parent = "other")
            )
        )

        dao.replaceParent(1, "dir", listOf(Track(id = "new", serverId = 1, parent = "dir")))

        assertEquals(setOf("new", "other"), dao.get().map { it.id }.toSet())
    }

    @Test
    fun `song pages follow the title and never repeat or skip a song`() {
        val titles = listOf("banana", "Apple", "cherry", "apple", "Date")
        dao.upsert(titles.mapIndexed { i, title -> Track(id = "$i", serverId = 1, title = title) })

        val pages = (0..2).map { page -> dao.page(size = 2, offset = page * 2).map { it.title } }

        assertEquals(
            listOf(listOf("Apple", "apple"), listOf("banana", "cherry"), listOf("Date")),
            pages
        )
        assertEquals(emptyList<Track>(), dao.page(size = 2, offset = 6))
    }
}
