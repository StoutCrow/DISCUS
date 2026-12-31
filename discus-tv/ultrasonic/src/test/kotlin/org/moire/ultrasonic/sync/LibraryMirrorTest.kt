package org.moire.ultrasonic.sync

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.anyOrNull
import org.mockito.kotlin.eq
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.times
import org.mockito.kotlin.verify
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.MetaDatabase
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Artist
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicService
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class LibraryMirrorTest {
    private lateinit var db: MetaDatabase
    private val service: MusicService = mock()
    private val progress = MemoryProgress()
    private var now = 1_000_000_000L
    private var albums = listOf(album("a1", 2), album("a2", 1))
    private var playlists = listOf(Playlist("p1", "Mix", songCount = "1", changed = "5"))

    @Before
    fun setUp() {
        db = Room.inMemoryDatabaseBuilder(
            ApplicationProvider.getApplicationContext(),
            MetaDatabase::class.java
        ).allowMainThreadQueries().build()
        whenever(service.getArtists(true)).thenAnswer { listOf(Artist("ar1", SERVER, "Band")) }
        whenever(
            service.getAlbumList2(
                eq(AlbumListType.SORTED_BY_NAME),
                any(),
                any(),
                anyOrNull(),
                anyOrNull()
            )
        ).thenAnswer { inv ->
            val size = inv.getArgument<Int>(1)
            val offset = inv.getArgument<Int>(2)
            albums.drop(offset).take(size)
        }
        whenever(service.getAlbumAsDir(any(), anyOrNull(), eq(true))).thenAnswer { inv ->
            val id = inv.getArgument<String>(0)
            val count = albums.first { it.id == id }.songCount!!.toInt()
            dir((1..count).map { track("$id-t$it", id) })
        }
        whenever(service.getPlaylists(true)).thenAnswer { playlists }
        whenever(service.getPlaylist(any(), any())).thenAnswer { dir(listOf(track("a1-t1", "a1"))) }
    }

    @After
    fun tearDown() = db.close()

    private fun mirror(pending: Set<String> = emptySet()) =
        LibraryMirror(db, service, SERVER, progress, { pending }, { now })

    @Test
    fun `first pass copies artists, albums, songs and playlists`() {
        val result = mirror().run()
        result.done.shouldBeTrue()
        result.albumsFetched shouldBeEqualTo 2
        db.artistDao().get().map { it.name } shouldBeEqualTo listOf("Band")
        db.albumDao().allIds().toSet() shouldBeEqualTo setOf("a1", "a2")
        db.trackDao().byAlbum("a1").size shouldBeEqualTo 2
        db.mirrorPlaylistDao().trackIds("p1") shouldBeEqualTo listOf("a1-t1")
        progress.get(SERVER).mirrored.shouldBeTrue()
    }

    @Test
    fun `a pass tells how far it is`() {
        val seen = mutableListOf<SyncStep?>()
        whenever(service.getAlbumAsDir(any(), anyOrNull(), eq(true))).thenAnswer { inv ->
            seen += SyncStatus.current
            dir(listOf(track("${inv.getArgument<String>(0)}-t1", inv.getArgument(0))))
        }
        whenever(service.getPlaylist(any(), any())).thenAnswer {
            seen += SyncStatus.current
            dir(emptyList())
        }
        SyncStatus.during(SyncJob.SERVER) { mirror().run() }
        seen shouldBeEqualTo listOf(
            SyncStep(SyncStage.ALBUMS, 0, 2),
            SyncStep(SyncStage.ALBUMS, 1, 2),
            SyncStep(SyncStage.PLAYLISTS, 0, 1)
        )
        SyncStatus.current shouldBeEqualTo null
    }

    @Test
    fun `the number of albums is only told when it can be right`() {
        LibraryMirror.albumsInAll(500, false, 1240) shouldBeEqualTo 1240
        LibraryMirror.albumsInAll(500, false, 300) shouldBeEqualTo 0
        LibraryMirror.albumsInAll(700, true, 1240) shouldBeEqualTo 700
    }

    @Test
    fun `second pass fetches only the album that changed`() {
        mirror().run()
        now += 1000
        albums = listOf(album("a1", 2), album("a2", 3))
        val result = mirror().run()
        result.albumsFetched shouldBeEqualTo 1
        result.playlistsFetched shouldBeEqualTo 0
        verify(service, times(1)).getAlbumAsDir(eq("a1"), anyOrNull(), eq(true))
        db.trackDao().byAlbum("a2").size shouldBeEqualTo 3
    }

    @Test
    fun `an album whose songs are stored fewer times than songCount is not fetched again`() {
        // Duplicate copies of a song collapse into one row, so rows < songCount for good.
        whenever(service.getAlbumAsDir(any(), anyOrNull(), eq(true))).thenAnswer { inv ->
            dir(listOf(track("${inv.getArgument<String>(0)}-t1", inv.getArgument(0))))
        }
        mirror().run()
        now += 1000
        mirror().run().albumsFetched shouldBeEqualTo 0
    }

    @Test
    fun `an album removed on the server is removed with its songs after a full listing`() {
        mirror().run()
        albums = listOf(album("a1", 2))
        val result = mirror().run()
        result.albumsDeleted shouldBeEqualTo 1
        db.albumDao().allIds() shouldBeEqualTo listOf("a1")
        db.trackDao().byAlbum("a2").size shouldBeEqualTo 0
    }

    @Test
    fun `a stopped pass resumes where it stopped and does not delete anything`() {
        var calls = 0
        val first = mirror().run(shouldStop = { calls++ >= 1 })
        first.done.shouldBeFalse()
        db.albumDao().allIds() shouldBeEqualTo listOf("a1")
        progress.get(SERVER).mirrored.shouldBeFalse()
        val second = mirror().run()
        second.done.shouldBeTrue()
        second.albumsFetched shouldBeEqualTo 1
        verify(service, times(1)).getArtists(true)
    }

    @Test
    fun `a week later every album is fetched again`() {
        mirror().run()
        now += LibraryMirror.FULL_EVERY_MS
        mirror().run().albumsFetched shouldBeEqualTo 2
    }

    @Test
    fun `a playlist with a waiting device change is neither refreshed nor deleted`() {
        mirror().run()
        playlists = emptyList()
        mirror(pending = setOf("p1")).run()
        db.mirrorPlaylistDao().playlist("p1")?.name shouldBeEqualTo "Mix"
        mirror().run()
        db.mirrorPlaylistDao().playlist("p1") shouldBeEqualTo null
    }

    @Test
    fun `an empty album listing never wipes the mirror`() {
        mirror().run()
        albums = emptyList()
        mirror().run()
        db.albumDao().allIds().size shouldBeEqualTo 2
        verify(service, never()).getAlbumAsDir(eq("zz"), anyOrNull(), eq(true))
    }

    private class MemoryProgress : MirrorProgress {
        private val map = HashMap<Int, MirrorCursor>()
        override fun get(serverId: Int) = map[serverId] ?: MirrorCursor()
        override fun put(serverId: Int, cursor: MirrorCursor) {
            map[serverId] = cursor
        }
    }

    private companion object {
        const val SERVER = 3

        fun album(id: String, songs: Long) =
            Album(id, SERVER, title = "Album $id", songCount = songs, artist = "Band")

        fun track(id: String, albumId: String) =
            Track(id = id, serverId = SERVER, albumId = albumId, title = "Song $id")

        fun dir(tracks: List<Track>) = MusicDirectory().apply { addAll(tracks) }
    }
}
