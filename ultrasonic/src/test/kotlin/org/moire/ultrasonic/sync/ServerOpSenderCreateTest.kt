package org.moire.ultrasonic.sync

import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test
import org.mockito.kotlin.any
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.doThrow
import org.mockito.kotlin.eq
import org.mockito.kotlin.mock
import org.mockito.kotlin.verify
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory

class ServerOpSenderCreateTest {
    private val service: MusicService = mock()
    private val factory: MusicServiceFactory = mock {
        onBlocking { forServer(1) } doReturn MusicServiceFactory.ServerService(service, mock())
    }

    private fun op(kind: OpKind, payload: String?, remote: String? = null) = PendingOpRow(
        serverId = 1,
        kind = kind.name,
        targetKey = "L5",
        remoteId = remote,
        payload = payload,
        coalesceKey = "1|pl|L5",
        createdAt = 1,
        updatedAt = 1
    )

    private val create = op(OpKind.PL_CREATE, PlaylistPayload("Mix", listOf("a", "b")).encode())

    @Test
    fun `the id the server returns is used and no list is fetched`() {
        whenever(service.createPlaylistReturningId(eq(null), eq("Mix"), any())) doReturn "pl-7"
        ServerOpSender(factory).send(create) shouldBeEqualTo SendResult.Created("pl-7")
        verify(service, org.mockito.kotlin.never()).getPlaylists(any())
    }

    @Test
    fun `without a returned id the newest playlist of that name is taken`() {
        whenever(service.createPlaylistReturningId(eq(null), eq("Mix"), any())) doReturn null
        whenever(service.getPlaylists(true)) doReturn listOf(
            Playlist("3", "Mix", created = "2026-01-01T00:00:00"),
            Playlist("4", "Mix", created = "2026-06-01T00:00:00"),
            Playlist("5", "Mix 2", created = "2026-07-01T00:00:00")
        )
        ServerOpSender(factory).send(create) shouldBeEqualTo SendResult.Created("4")
    }

    @Test
    fun `no match at all still counts as sent`() {
        whenever(service.getPlaylists(true)) doReturn emptyList()
        ServerOpSender(factory).send(create) shouldBeEqualTo SendResult.Ok
    }

    @Test
    fun `a change for a deleted server is rejected, not retried`() {
        val gone: MusicServiceFactory = mock {
            onBlocking { forServer(1) } doThrow IllegalArgumentException("Server 1 was deleted")
        }
        val scrobble = op(OpKind.SCROBBLE, "1234", remote = "song-1")
        (ServerOpSender(gone).send(scrobble) is SendResult.Rejected) shouldBeEqualTo true
    }

    @Test
    fun `a scrobble op sends the song and play time to its own server`() {
        val scrobble = op(OpKind.SCROBBLE, "1234", remote = "song-1")
        ServerOpSender(factory).send(scrobble) shouldBeEqualTo SendResult.Ok
        verify(service).scrobble("song-1", true, 1234L)
    }
}
