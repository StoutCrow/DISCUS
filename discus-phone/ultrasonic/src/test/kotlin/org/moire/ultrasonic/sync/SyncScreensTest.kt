package org.moire.ultrasonic.sync

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.overlay.SyncLogRow
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SyncScreensTest {
    private lateinit var f: OverlayFixture

    @Before
    fun setUp() {
        f = OverlayFixture()
        f.config(1)
    }

    @After
    fun tearDown() = f.close()

    // Item 4: the snapshot

    private fun track(id: String, rating: Int?) = Track(id).apply {
        title = "T$id"
        artist = "A"
        album = "B"
        userRating = rating
    }

    @Test
    fun `starred songs stay starred and cached rated songs are added without a star state`() {
        val merged = StarredSnapshotSource.merge(
            starred = listOf(track("1", 4)),
            cached = listOf(track("1", 2), track("2", 5), track("3", null), track("4", 0))
        )
        merged.map { it.songId } shouldBeEqualTo listOf("1", "2")
        merged[0].starred shouldBeEqualTo true
        merged[0].rating shouldBeEqualTo 4 // the fresh starred value beats the cache
        merged[1].starred shouldBeEqualTo null
        merged[1].ratingReported shouldBeEqualTo true
        merged[1].rating shouldBeEqualTo 5
    }

    @Test
    fun `a cached song with no rating is never reported`() {
        StarredSnapshotSource.merge(emptyList(), listOf(track("9", null))) shouldBeEqualTo
            emptyList()
    }

    // Item 8: pending list

    @Test
    fun `pending rows name the song and clear or retry by id`() {
        val key = f.resolver.resolve(song("Blue"), TrackSource.server(1, "s1"))!!
        f.outbox.enqueue(NewOp(1, OpKind.RATE, key.value, "s1", "4"))
        f.outbox.enqueue(
            NewOp(
                1,
                OpKind.PL_REPLACE,
                "L7",
                "p1",
                PlaylistPayload("Mix", listOf("a", "b")).encode()
            )
        )
        val model = PendingModel(f.dao)
        val rows = model.rows()
        rows.size shouldBeEqualTo 2
        rows.first { it.kind == OpKind.RATE }.subject shouldBeEqualTo "blue"
        rows.first { it.kind == OpKind.RATE }.value shouldBeEqualTo "4"
        rows.first { it.kind == OpKind.PL_REPLACE }.let {
            it.subject shouldBeEqualTo "Mix"
            it.value shouldBeEqualTo "2"
        }

        model.clear(listOf(rows.first { it.kind == OpKind.RATE }.id))
        model.rows().map { it.kind } shouldBeEqualTo listOf(OpKind.PL_REPLACE)
        model.clear(emptyList()) // nothing selected: nothing happens
        model.rows().size shouldBeEqualTo 1
        model.clearAll()
        model.rows().size shouldBeEqualTo 0
    }

    @Test
    fun `retry makes a waiting change due now`() {
        f.outbox.enqueue(NewOp(1, OpKind.SCROBBLE, "k", "song", "5"))
        val id = f.dao.allOps().single().id
        PendingModel(f.dao).retry(listOf(id))
        f.dao.dueOps(f.now, 10).map { it.id } shouldBeEqualTo listOf(id)
    }

    // Item 8: undo list

    private fun log(run: Long, time: Long, n: Int, undone: Boolean = false) = repeat(n) { i ->
        f.dao.insertLog(
            listOf(
                SyncLogRow(
                    runId = run,
                    time = time + i,
                    serverId = 1,
                    trackKey = "k$i",
                    field = "RATING",
                    oldValue = null,
                    newValue = "3",
                    source = "import",
                    target = "OVERLAY",
                    undone = undone
                )
            )
        )
    }

    @Test
    fun `undo list has one row per run, newest first, without undone runs`() {
        log(1, 100, 2)
        log(2, 200, 3)
        log(3, 300, 1, undone = true)
        val runs = RunsModel(f.dao, f.engine).runs()
        runs.map { it.runId } shouldBeEqualTo listOf(2L, 1L)
        runs.map { it.changes } shouldBeEqualTo listOf(3, 2)
    }

    @Test
    fun `undo list is capped`() {
        (1L..40L).forEach { log(it, it * 10, 1) }
        RunsModel(f.dao, f.engine).runs().size shouldBeEqualTo 30
    }

    // Item 9: first-run notice

    @Test
    fun `the first-run notice shows once and never switches anything on`() {
        val prefs = ApplicationProvider.getApplicationContext<Context>()
            .getSharedPreferences("notice-test", Context.MODE_PRIVATE)
        prefs.edit().clear().commit()
        val notice = SyncFirstRunNotice { prefs }
        notice.shouldShow().shouldBeTrue()
        notice.markShown()
        notice.shouldShow().shouldBeFalse()
        SyncMode.parse(null) shouldBeEqualTo SyncMode.OFF
    }
}
