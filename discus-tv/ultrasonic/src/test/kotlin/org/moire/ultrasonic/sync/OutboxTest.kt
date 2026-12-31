package org.moire.ultrasonic.sync

import java.io.IOException
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.api.subsonic.SubsonicError
import org.moire.ultrasonic.api.subsonic.SubsonicRESTException
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class OutboxTest {
    private lateinit var f: OverlayFixture
    private val sent = ArrayList<PendingOpRow>()
    private var next: (PendingOpRow) -> SendResult = { SendResult.Ok }

    @Before
    fun setUp() {
        f = OverlayFixture()
        sent.clear()
        next = { SendResult.Ok }
    }

    @After
    fun tearDown() = f.close()

    private fun processor(
        unsupported: MutableList<Int> = ArrayList(),
        onSent: (PendingOpRow, String?) -> Unit = {
                _,
                _
            ->
        }
    ) = OutboxProcessor(f.dao, {
        sent += it
        next(it)
    }, f.clock, { id, _ -> unsupported += id }, onSent)

    private fun rate(server: Int, key: String, value: Int) =
        f.outbox.enqueue(NewOp(server, OpKind.RATE, key, "r-$key", value.toString()))

    @Test
    fun `the last rating for a song replaces earlier ones`() {
        rate(1, "k", 2)
        rate(1, "k", 3)
        rate(1, "k", 5)
        rate(2, "k", 1)
        f.dao.allOps().map { it.serverId to it.payload } shouldBeEqualTo listOf(1 to "5", 2 to "1")
    }

    @Test
    fun `rating and star are separate changes`() {
        rate(1, "k", 2)
        f.outbox.enqueue(NewOp(1, OpKind.STAR, "k", "r", "1"))
        f.outbox.enqueue(NewOp(1, OpKind.STAR, "k", "r", "0"))
        f.dao.allOps().map { it.kind to it.payload } shouldBeEqualTo
            listOf("RATE" to "2", "STAR" to "0")
    }

    @Test
    fun `playlist changes merge and a create then delete cancels`() {
        f.outbox.enqueue(
            NewOp(1, OpKind.PL_CREATE, "L1", null, PlaylistPayload("A", listOf("1")).encode())
        )
        f.outbox.enqueue(
            NewOp(1, OpKind.PL_REPLACE, "L1", null, PlaylistPayload("A", listOf("1", "2")).encode())
        )
        f.dao.allOps().single().let {
            it.kind shouldBeEqualTo "PL_CREATE"
            PlaylistPayload.decode(it.payload).songIds shouldBeEqualTo listOf("1", "2")
        }
        f.outbox.enqueue(NewOp(1, OpKind.PL_DELETE, "L1", null, null))
        f.dao.allOps().isEmpty().shouldBeTrue()
        // replace then delete leaves the delete
        f.outbox.enqueue(
            NewOp(1, OpKind.PL_REPLACE, "L2", "r2", PlaylistPayload("B", listOf("9")).encode())
        )
        f.outbox.enqueue(NewOp(1, OpKind.PL_DELETE, "L2", "r2", null))
        f.dao.allOps().single().kind shouldBeEqualTo "PL_DELETE"
    }

    @Test
    fun `payload round trips with keys`() {
        val p = PlaylistPayload("Name", listOf("a", "b"), listOf("k1", "k2"))
        PlaylistPayload.decode(p.encode()) shouldBeEqualTo p
        PlaylistPayload.decode(PlaylistPayload(null, emptyList()).encode()) shouldBeEqualTo
            PlaylistPayload(null, emptyList())
    }

    @Test
    fun `fails three times then succeeds with growing waits`() {
        rate(1, "k", 4)
        var calls = 0
        next = { if (++calls <= 3) SendResult.Retry("offline") else SendResult.Ok }
        val p = processor()
        var run = p.runDue()
        run.retried shouldBeEqualTo 1
        val firstWait = f.dao.allOps().single().nextAttemptAt - f.now
        firstWait shouldBeEqualTo OutboxBackoff.BASE_MS
        // not due yet: nothing is sent
        p.runDue().sent shouldBeEqualTo 0
        calls shouldBeEqualTo 1
        f.now += firstWait
        p.runDue().retried shouldBeEqualTo 1
        (f.dao.allOps().single().nextAttemptAt - f.now) shouldBeEqualTo OutboxBackoff.BASE_MS * 2
        f.now += OutboxBackoff.BASE_MS * 2
        p.runDue().retried shouldBeEqualTo 1
        f.now += OutboxBackoff.BASE_MS * 4
        run = p.runDue()
        run.sent shouldBeEqualTo 1
        f.dao.allOps().isEmpty().shouldBeTrue()
        // the agreed value was recorded as the base
        f.dao.syncState("k", 1)!!.lastRating shouldBeEqualTo 4
    }

    @Test
    fun `backoff is capped at six hours`() {
        OutboxBackoff.delayMs(0) shouldBeEqualTo 30_000L
        OutboxBackoff.delayMs(30) shouldBeEqualTo OutboxBackoff.CAP_MS
        OutboxBackoff.CAP_MS shouldBeEqualTo 6L * 3600 * 1000
    }

    @Test
    fun `a dead server costs one request, other servers still go out`() {
        rate(1, "a", 1)
        rate(1, "b", 2)
        rate(2, "c", 3)
        next = { if (it.serverId == 1) SendResult.Retry("down") else SendResult.Ok }
        val run = processor().runDue()
        sent.count { it.serverId == 1 } shouldBeEqualTo 1
        run.sent shouldBeEqualTo 1
        f.dao.allOps().all { it.serverId == 1 }.shouldBeTrue()
    }

    @Test
    fun `auth failure pauses that server until retry now`() {
        rate(1, "a", 1)
        next = { SendResult.AuthFailed("401") }
        val run = processor().runDue()
        run.pausedServers shouldBeEqualTo setOf(1)
        f.dao.allOps().single().paused.shouldBeTrue()
        next = { SendResult.Ok }
        processor().runDue().sent shouldBeEqualTo 0
        f.dao.retryAllNow()
        processor().runDue().sent shouldBeEqualTo 1
    }

    @Test
    fun `unsupported drops the change and tells the caller`() {
        rate(1, "a", 1)
        next = { SendResult.Unsupported("no setRating") }
        val unsupported = ArrayList<Int>()
        val run = processor(unsupported).runDue()
        unsupported shouldBeEqualTo listOf(1)
        run.unsupportedServers shouldBeEqualTo setOf(1)
        f.dao.allOps().isEmpty().shouldBeTrue()
    }

    @Test
    fun `a change replaced while it was in flight is not deleted`() {
        rate(1, "k", 2)
        var again = true
        next = {
            if (again) {
                again = false
                f.now += 10
                rate(1, "k", 5) // the user rates again while the old one is being sent
            }
            SendResult.Ok
        }
        processor().runDue()
        // the first send finished but the newer value must still go out (it was sent in the same run)
        sent.map { it.payload } shouldBeEqualTo listOf("2", "5")
        f.dao.allOps().isEmpty().shouldBeTrue()
    }

    @Test
    fun `playlist created gives the new remote id to the callback`() {
        f.outbox.enqueue(
            NewOp(1, OpKind.PL_CREATE, "L7", null, PlaylistPayload("N", listOf("1")).encode())
        )
        next = { SendResult.Created("remote-9") }
        var created: String? = null
        processor(onSent = { _, id -> created = id }).runDue()
        created shouldBeEqualTo "remote-9"
    }

    @Test
    fun `errors are classified`() {
        SendClassifier.classify(IOException("timeout")) shouldBeEqualTo SendResult.Retry("timeout")
        (
            SendClassifier.classify(
                IOException("Server error, code: 404")
            ) is SendResult.Unsupported
            ).shouldBeTrue()
        (
            SendClassifier.classify(
                IOException("Server error, code: 502")
            ) is SendResult.Retry
            ).shouldBeTrue()
        (
            SendClassifier.classify(
                IOException("Server error, code: 401")
            ) is SendResult.AuthFailed
            ).shouldBeTrue()
        (
            SendClassifier.classify(
                SubsonicRESTException(SubsonicError.WrongUsernameOrPassword)
            ) is SendResult.AuthFailed
            )
            .shouldBeTrue()
        (
            SendClassifier.classify(
                SubsonicRESTException(SubsonicError.RequestedDataWasNotFound)
            ) is SendResult.Rejected
            )
            .shouldBeTrue()
        (
            SendClassifier.classify(
                SubsonicRESTException(SubsonicError.IncompatibleServerProtocolVersion)
            ) is SendResult.Unsupported
            )
            .shouldBeTrue()
        f.dao.pendingCount() shouldBeEqualTo 0
        SendClassifier.classify(IOException()).let {
            (it as SendResult.Retry).message.shouldBeNull()
        }
    }
}
