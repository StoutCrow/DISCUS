package org.moire.ultrasonic.sync

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.junit.After
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.anyOrNull
import org.mockito.kotlin.argumentCaptor
import org.mockito.kotlin.eq
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.verify
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.data.MetaDatabase
import org.moire.ultrasonic.data.MirrorPlaylist
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicService
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class ServerPlaylistsTest {
    private val fx = OverlayFixture()
    private val meta: MetaDatabase = Room.inMemoryDatabaseBuilder(
        ApplicationProvider.getApplicationContext(),
        MetaDatabase::class.java
    ).allowMainThreadQueries().build()
    private val edits = ServerPlaylists(fx.dao, fx.outbox, { meta }, fx.clock)
    private val mirror = meta.mirrorPlaylistDao()

    @After
    fun tearDown() {
        fx.close()
        meta.close()
    }

    private fun serverHas(vararg ids: String) =
        mirror.replace(MirrorPlaylist("p1", "Mix", comment = "c", public = true), ids.toList())

    private fun waiting() = fx.dao.allOps().single()

    @Test
    fun `an edit shows at once and queues one replace that remembers the server list`() {
        serverHas("a", "b", "c")
        edits.move(1, "p1", 0, 2)
        mirror.trackIds("p1") shouldBeEqualTo listOf("b", "c", "a")
        val payload = PlaylistPayload.decode(waiting().payload)
        payload.songIds shouldBeEqualTo listOf("b", "c", "a")
        payload.base shouldBeEqualTo listOf("a", "b", "c")
        edits.pendingIds(1) shouldBeEqualTo setOf("p1")
    }

    @Test
    fun `a second edit keeps the base of the first`() {
        serverHas("a", "b")
        edits.add(1, "p1", listOf("c"))
        edits.removeAt(1, "p1", 0)
        val payload = PlaylistPayload.decode(waiting().payload)
        payload.songIds shouldBeEqualTo listOf("b", "c")
        payload.base shouldBeEqualTo listOf("a", "b")
    }

    @Test
    fun `when the server changed meanwhile the send merges and backs up the server list`() {
        serverHas("a", "b")
        edits.add(1, "p1", listOf("c"))
        // Someone else added "x" on the server.
        val result = edits.resolve(
            1,
            "p1",
            PlaylistPayload.decode(waiting().payload),
            listOf("a", "b", "x")
        )
        result.toSet() shouldBeEqualTo setOf("a", "b", "x", "c")
        fx.dao.playlistBackups(1, "p1").single().songIds shouldBeEqualTo "a\nb\nx"
    }

    @Test
    fun `send replaces the list and renames when the name changed`() {
        serverHas("a")
        edits.update(1, "p1", "New name", "c", true)
        val service: MusicService = mock()
        whenever(service.getPlaylist(eq("p1"), any())).thenReturn(
            MusicDirectory().apply {
                name = "Mix"
                add(Track(id = "a"))
            }
        )
        whenever(
            service.getPlaylists(true)
        ).thenReturn(listOf(Playlist("p1", "Mix", comment = "c", public = true)))
        edits.send(service, waiting()) shouldBeEqualTo SendResult.Ok
        val sent = argumentCaptor<List<Track>>()
        verify(service).createPlaylist(eq("p1"), anyOrNull(), sent.capture())
        sent.firstValue.map { it.id } shouldBeEqualTo listOf("a")
        verify(service).updatePlaylist("p1", "New name", "c", true)
    }

    @Test
    fun `send leaves name and flags alone when nothing about them changed`() {
        serverHas("a")
        edits.add(1, "p1", listOf("b"))
        val service: MusicService = mock()
        whenever(service.getPlaylist(eq("p1"), any())).thenReturn(
            MusicDirectory().apply {
                name = "Mix"
                add(Track(id = "a"))
            }
        )
        whenever(
            service.getPlaylists(true)
        ).thenReturn(listOf(Playlist("p1", "Mix", comment = "c", public = true)))
        edits.send(service, waiting())
        verify(service, never()).updatePlaylist(any(), anyOrNull(), anyOrNull(), any())
    }

    @Test
    fun `a playlist made and deleted before it reached the server leaves nothing`() {
        val id = edits.create(1, "Road", listOf("a"))
        edits.add(1, id, listOf("b"))
        OpKind.valueOf(waiting().kind) shouldBeEqualTo OpKind.PL_CREATE
        PlaylistPayload.decode(waiting().payload).songIds shouldBeEqualTo listOf("a", "b")
        edits.delete(1, id)
        fx.dao.allOps().size shouldBeEqualTo 0
        mirror.playlist(id).shouldBeNull()
    }

    @Test
    fun `a made playlist takes the server id once created`() {
        val id = edits.create(1, "Road", listOf("a"))
        edits.onSent(waiting(), "77")
        mirror.playlist(id).shouldBeNull()
        mirror.trackIds("77") shouldBeEqualTo listOf("a")
    }

    @Test
    fun `payload keeps old fields readable and round-trips the new ones`() {
        val old = PlaylistPayload("N", listOf("1"), listOf("k"))
        PlaylistPayload.decode(old.encode()) shouldBeEqualTo old
        val full = PlaylistPayload("N", listOf("1", "2"), emptyList(), listOf(), "note", false)
        PlaylistPayload.decode(full.encode()) shouldBeEqualTo full
    }
}
