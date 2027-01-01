package org.moire.ultrasonic.sync

import org.amshove.kluent.shouldBeEqualTo
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.service.PendingScrobble
import org.moire.ultrasonic.service.ScrobbleOutbox
import org.moire.ultrasonic.service.ScrobbleQueue
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class ScrobbleOutboxTest {
    private lateinit var f: OverlayFixture

    private class Memory(var text: String = "") : ScrobbleQueue.Store {
        override fun read() = text

        override fun write(value: String) {
            text = value
        }
    }

    @Before
    fun setUp() {
        f = OverlayFixture()
    }

    @After
    fun tearDown() = f.close()

    private fun legacy(vararg entries: PendingScrobble): ScrobbleQueue {
        val queue = ScrobbleQueue(Memory())
        entries.forEach { queue.add(it) }
        return queue
    }

    @Test
    fun `existing queue entries move to the outbox with server, song and play time`() {
        val old = legacy(
            PendingScrobble(1, "song-a", 1_000L),
            PendingScrobble(2, "song-b", 2_000L),
            PendingScrobble(1, "song-a", 3_000L) // the same song played twice: two entries
        )
        ScrobbleOutbox.migrate(old, f.outbox) shouldBeEqualTo 3
        old.size() shouldBeEqualTo 0
        val ops = f.dao.allOps()
        ops.size shouldBeEqualTo 3
        ops.map { Triple(it.serverId, it.remoteId, it.payload) }.toSet() shouldBeEqualTo setOf(
            Triple(1, "song-a", "1000"),
            Triple(2, "song-b", "2000"),
            Triple(1, "song-a", "3000")
        )
        ops.all { it.kind == "SCROBBLE" }.let { it shouldBeEqualTo true }
    }

    @Test
    fun `running the migration twice does not duplicate plays`() {
        val entries = arrayOf(PendingScrobble(1, "s", 5L), PendingScrobble(1, "t", 6L))
        ScrobbleOutbox.migrate(legacy(*entries), f.outbox)
        // a crash before the old queue was cleared: the same entries come again
        ScrobbleOutbox.migrate(legacy(*entries), f.outbox)
        f.dao.allOps().size shouldBeEqualTo 2
    }

    @Test
    fun `an empty queue moves nothing`() {
        ScrobbleOutbox.migrate(legacy(), f.outbox) shouldBeEqualTo 0
        f.dao.allOps().size shouldBeEqualTo 0
    }

    @Test
    fun `flush sends only scrobbles, not the ratings in front of them`() {
        f.config(1)
        repeat(60) { i ->
            f.outbox.enqueue(NewOp(1, OpKind.RATE, "k$i", "r$i", "3"))
        }
        f.outbox.enqueue(ScrobbleOutbox.toOp(PendingScrobble(1, "song", 9L)))
        val sent = ArrayList<PendingOpRow>()
        val processor = OutboxProcessor(f.dao, {
            sent += it
            SendResult.Ok
        }, f.clock)
        val scrobbles = ScrobbleOutbox(lazy { f.outbox }, lazy { processor })

        scrobbles.flush().sent shouldBeEqualTo 1
        sent.single().kind shouldBeEqualTo "SCROBBLE"
        f.dao.pendingCount() shouldBeEqualTo 60
    }

    @Test
    fun `a failing server keeps its scrobbles queued`() {
        f.outbox.enqueue(ScrobbleOutbox.toOp(PendingScrobble(1, "song", 9L)))
        val processor = OutboxProcessor(f.dao, { SendResult.Retry("offline") }, f.clock)
        ScrobbleOutbox(lazy { f.outbox }, lazy { processor }).flush().retried shouldBeEqualTo 1
        f.dao.pendingCount() shouldBeEqualTo 1
    }

    // PL_CREATE: finding the playlist the server just made

    private fun pl(id: String, name: String, created: String) =
        Playlist(id, name, created = created)

    @Test
    fun `duplicate playlist names pick the newest created, with numeric ids`() {
        val list = listOf(
            pl("9", "Mix", "2026-01-01T10:00:00"),
            pl("10", "Mix", "2026-02-01T10:00:00"),
            pl("11", "Other", "2026-03-01T10:00:00")
        )
        PlaylistFinder.newestNamed(list, "Mix")!!.id shouldBeEqualTo "10"
    }

    @Test
    fun `same created time falls back to the larger numeric id, not text order`() {
        val list = listOf(pl("9", "Mix", "t"), pl("10", "Mix", "t"))
        PlaylistFinder.newestNamed(list, "Mix")!!.id shouldBeEqualTo "10"
    }

    @Test
    fun `non numeric ids still work by created time`() {
        val list = listOf(
            pl("zz-old", "Mix", "2026-01-01T10:00:00"),
            pl("aa-new", "Mix", "2026-05-01T10:00:00")
        )
        PlaylistFinder.newestNamed(list, "Mix")!!.id shouldBeEqualTo "aa-new"
    }

    @Test
    fun `no playlist of that name gives null`() {
        PlaylistFinder.newestNamed(listOf(pl("1", "A", "t")), "B") shouldBeEqualTo null
    }
}
