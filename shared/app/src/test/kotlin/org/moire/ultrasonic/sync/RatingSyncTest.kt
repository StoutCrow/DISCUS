package org.moire.ultrasonic.sync

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class RatingSyncTest {
    private lateinit var f: OverlayFixture

    @Before
    fun setUp() {
        f = OverlayFixture()
    }

    @After
    fun tearDown() = f.close()

    private fun ops(): List<PendingOpRow> = f.dao.allOps()

    @Test
    fun `a rating is saved at once and queued for the server it was made on`() {
        f.config(1)
        val ref = SongRef(song(), TrackSource.server(1, "s-1"))
        val result = f.ratings.setRating(ref, 4) as SubmitResult.Saved
        result.queued shouldBeEqualTo 1
        f.dao.state(result.key.value)!!.rating shouldBeEqualTo 4
        f.dao.state(result.key.value)!!.ratingAt shouldBeEqualTo f.now
        ops().single().let {
            it.serverId shouldBeEqualTo 1
            it.kind shouldBeEqualTo "RATE"
            it.remoteId shouldBeEqualTo "s-1"
            it.payload shouldBeEqualTo "4"
        }
    }

    @Test
    fun `a rating on server 2 never goes to the active server 1`() {
        f.config(1)
        f.config(2, SyncMode.OFF) // off: but it is the server the user rated on
        f.ratings.setRating(SongRef(song(), TrackSource.server(2, "x")), 5)
        ops().map { it.serverId } shouldBeEqualTo listOf(2)
    }

    @Test
    fun `the same song on two servers is linked and the other mirrored server hears it`() {
        f.config(1)
        f.config(2)
        f.config(3, SyncMode.PULL_ONLY)
        f.ratings.setRating(SongRef(song(), TrackSource.server(1, "a")), 2)
        // seen on server 2 and 3 (different ids, 1 s duration difference)
        f.ratings.setStarred(SongRef(song(duration = 182), TrackSource.server(2, "b")), true)
        f.ratings.setStarred(SongRef(song(duration = 180), TrackSource.server(3, "c")), false)
        val key = f.dao.link("SERVER", "2", "b")!!.trackKey
        f.dao.link("SERVER", "1", "a")!!.trackKey shouldBeEqualTo key
        f.dao.link("SERVER", "3", "c")!!.trackKey shouldBeEqualTo key
        f.now += 1
        f.ratings.setRating(SongRef(song(), TrackSource.server(1, "a")), 5)
        // origin (1) and mirrored (2) get the rating; the pull-only server (3) does not
        ops().filter { it.kind == "RATE" }.map { it.serverId }.sorted() shouldBeEqualTo listOf(1, 2)
        ops().first { it.kind == "RATE" && it.serverId == 2 }.remoteId shouldBeEqualTo "b"
    }

    @Test
    fun `a server without rating support is skipped and the rating stays on the device`() {
        f.config(1, rating = false)
        val saved = f.ratings.setRating(
            SongRef(song(), TrackSource.server(1, "a")),
            3
        ) as SubmitResult.Saved
        saved.queued shouldBeEqualTo 0
        f.dao.state(saved.key.value)!!.rating shouldBeEqualTo 3
        // stars still go through
        (
            f.ratings.setStarred(
                SongRef(song(), TrackSource.server(1, "a")),
                true
            ) as SubmitResult.Saved
            ).queued shouldBeEqualTo
            1
    }

    @Test
    fun `sd tracks take five star ratings and keep them by path link`() {
        val ref = SongRef(song(), TrackSource.sd("ABCD-1234", "/storage/ABCD-1234/Music/a.mp3"))
        val saved = f.ratings.setRating(ref, 5) as SubmitResult.Saved
        saved.queued shouldBeEqualTo 0
        f.ratings.stateOf(ref)!!.rating shouldBeEqualTo 5
        // MediaStore ids changed after a re-index: the link is the path, so the rating is still found
        f.ratings.stateOf(
            SongRef(song(), TrackSource.sd("ABCD-1234", "/storage/ABCD-1234/Music/a.mp3"))
        )!!
            .rating shouldBeEqualTo 5
    }

    @Test
    fun `clearing a rating sends 0 and keeps the overlay unrated`() {
        f.config(1)
        val ref = SongRef(song(), TrackSource.server(1, "a"))
        f.ratings.setRating(ref, 4)
        f.ratings.setRating(ref, null)
        ops().single().payload shouldBeEqualTo "0"
        f.ratings.stateOf(ref)!!.rating.shouldBeNull()
    }

    @Test
    fun `a song with nothing to key on gives no key`() {
        (
            f.ratings.setRating(
                SongRef(TrackIdentity(), TrackSource.sd("v", "")),
                3
            ) is SubmitResult.NoKey
            ).shouldBeTrue()
    }
}
