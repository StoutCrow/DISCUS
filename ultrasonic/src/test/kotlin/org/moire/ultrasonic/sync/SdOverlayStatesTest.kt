package org.moire.ultrasonic.sync

import org.amshove.kluent.shouldBeEqualTo
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.SdOverlayStates
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SdOverlayStatesTest {
    private lateinit var f: OverlayFixture

    @Before
    fun setUp() {
        f = OverlayFixture()
    }

    @After
    fun tearDown() = f.close()

    private fun rate(path: String, title: String, rating: Int?, star: Boolean?) {
        val ref = SongRef(song(title = title), TrackSource.sd("V", path))
        if (rating != null) f.ratings.setRating(ref, rating)
        if (star != null) f.ratings.setStarred(ref, star)
    }

    @Test
    fun `finds states by path in one batch and skips unknown files`() {
        rate("/v/a.mp3", "A", 4, true)
        rate("/v/b.mp3", "B", null, false)
        val states = SdOverlayStates(f.dao).byPath(listOf("/v/a.mp3", "/v/b.mp3", "/v/none.mp3"))
        states.keys shouldBeEqualTo setOf("/v/a.mp3", "/v/b.mp3")
        states.getValue("/v/a.mp3").rating shouldBeEqualTo 4
        states.getValue("/v/b.mp3").starred shouldBeEqualTo false
    }

    @Test
    fun `lists the starred paths only`() {
        rate("/v/a.mp3", "A", null, true)
        rate("/v/b.mp3", "B", null, false)
        SdOverlayStates(f.dao).starredPaths() shouldBeEqualTo setOf("/v/a.mp3")
    }

    @Test
    fun `more paths than one chunk still work`() {
        val paths = (1..900).map { "/v/$it.mp3" }
        rate(paths.last(), "Last", 5, null)
        SdOverlayStates(f.dao).byPath(paths).keys shouldBeEqualTo setOf(paths.last())
    }
}
