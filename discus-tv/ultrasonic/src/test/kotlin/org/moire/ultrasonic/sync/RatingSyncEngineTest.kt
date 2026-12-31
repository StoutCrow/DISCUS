package org.moire.ultrasonic.sync

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.overlay.SyncStateRow
import org.moire.ultrasonic.data.overlay.UserTrackState
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class RatingSyncEngineTest {
    private lateinit var f: OverlayFixture

    @Before
    fun setUp() {
        f = OverlayFixture()
        f.config(1)
    }

    @After
    fun tearDown() = f.close()

    private fun remote(
        id: String,
        rating: Int?,
        starred: Boolean? = null,
        title: String = "Song One"
    ) = RemoteSong(id, song(title = title), rating, ratingReported = true, starred = starred)

    private fun keyOf(id: String) = f.dao.link("SERVER", "1", id)!!.trackKey

    @Test
    fun `dry run writes no ratings and applying imports into unrated songs only`() {
        // device already rates "Two" 5, has nothing for "One"
        f.ratings.setRating(SongRef(song(title = "Two"), TrackSource.sd("v", "/p/two.mp3")), 5)
        val plan = f.engine.plan(1, listOf(remote("a", 4), remote("b", 2, title = "Two")))
        plan.pulls shouldBeEqualTo 1
        plan.pushes shouldBeEqualTo 0
        plan.skipped shouldBeEqualTo 1 // first link, both set: left alone
        f.dao.state(keyOf("a")).shouldBeNull()
        val result = f.engine.apply(plan)
        result.pulled shouldBeEqualTo 1
        f.dao.state(keyOf("a"))!!.rating shouldBeEqualTo 4
        f.dao.state(keyOf("b"))!!.rating shouldBeEqualTo 5 // not overwritten
        f.dao.allOps().isEmpty().shouldBeTrue()
        f.dao.syncState(keyOf("a"), 1)!!.lastRating shouldBeEqualTo 4
    }

    @Test
    fun `first link can push the device values when the user picks that`() {
        f.ratings.setRating(SongRef(song(), TrackSource.sd("v", "/p/one.mp3")), 3)
        val plan = f.engine.plan(1, listOf(remote("a", null)), FirstLinkChoice.PUSH_DEVICE)
        plan.pushes shouldBeEqualTo 1
        f.engine.apply(plan).queued shouldBeEqualTo 1
        f.dao.allOps().single().let {
            it.remoteId shouldBeEqualTo "a"
            it.payload shouldBeEqualTo "3"
        }
    }

    @Test
    fun `first link with skip leaves everything`() {
        val plan = f.engine.plan(1, listOf(remote("a", 4)), FirstLinkChoice.SKIP)
        plan.isEmpty.shouldBeTrue()
    }

    @Test
    fun `later runs use the base so remote changed pulls, both changed is a conflict`() {
        val key = f.resolver.resolve(song(), TrackSource.server(1, "a"))!!.value
        f.dao.upsertState(UserTrackState(key, rating = 3, ratingAt = 1))
        f.dao.upsertSyncState(SyncStateRow(key, 1, true, 3, false, null, 1))
        // server changed to 5, device unchanged: pull
        var plan = f.engine.plan(1, listOf(remote("a", 5)))
        plan.items.single().decision.action shouldBeEqualTo MergeAction.PULL
        // device changed to 1 and server to 5: conflict, device wins by default
        f.dao.upsertState(UserTrackState(key, rating = 1, ratingAt = 2))
        plan = f.engine.plan(1, listOf(remote("a", 5)))
        plan.conflicts shouldBeEqualTo 1
        plan.items.single().decision.action shouldBeEqualTo MergeAction.PUSH
        // the same with a master server
        f.config(1, master = true)
        plan = f.engine.plan(1, listOf(remote("a", 5)))
        plan.items.single().decision.action shouldBeEqualTo MergeAction.PULL
    }

    @Test
    fun `a server that is off is not planned, one without rating support only syncs stars`() {
        f.config(1, SyncMode.OFF)
        f.engine.plan(1, listOf(remote("a", 4, true))).items.isEmpty().shouldBeTrue()
        f.config(1, rating = false)
        val plan = f.engine.plan(1, listOf(remote("a", 4, true)))
        plan.items.map { it.field } shouldBeEqualTo listOf(SyncField.STAR)
    }

    @Test
    fun `stars are pulled and undo puts everything back`() {
        val plan = f.engine.plan(1, listOf(remote("a", 4, true)))
        plan.pulls shouldBeEqualTo 2
        val run = f.engine.apply(plan)
        f.dao.state(keyOf("a"))!!.starred.shouldBeTrue()
        f.dao.state(keyOf("a"))!!.rating shouldBeEqualTo 4
        f.engine.undo(run.runId) shouldBeEqualTo 2
        f.dao.state(keyOf("a"))!!.starred shouldBeEqualTo false
        f.dao.state(keyOf("a"))!!.rating.shouldBeNull()
        // nothing left to undo
        f.engine.undo(run.runId) shouldBeEqualTo 0
    }

    @Test
    fun `undo of a push sends the old server value back`() {
        val key = f.resolver.resolve(song(), TrackSource.server(1, "a"))!!.value
        f.dao.upsertState(UserTrackState(key, rating = 5, ratingAt = 2))
        f.dao.upsertSyncState(SyncStateRow(key, 1, true, 3, false, null, 1))
        val run = f.engine.apply(f.engine.plan(1, listOf(remote("a", 3))))
        f.dao.allOps().single().payload shouldBeEqualTo "5"
        f.engine.undo(run.runId)
        f.dao.allOps().single().payload shouldBeEqualTo "3"
    }

    @Test
    fun `agreeing sides record a base without a plan line`() {
        val key = f.resolver.resolve(song(), TrackSource.server(1, "a"))!!.value
        f.dao.upsertState(UserTrackState(key, rating = 4, ratingAt = 2))
        val plan = f.engine.plan(1, listOf(remote("a", 4)))
        f.engine.apply(plan)
        f.dao.syncState(key, 1)!!.lastRating shouldBeEqualTo 4
        f.engine.plan(1, listOf(remote("a", 4))).items.isEmpty().shouldBeTrue()
    }
}
