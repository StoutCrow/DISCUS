package org.moire.ultrasonic.service

import androidx.media3.common.HeartRating
import androidx.media3.common.StarRating
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.anyOrNull
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.doThrow
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.verify
import org.moire.ultrasonic.data.LocalStars
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.sync.OverlayFixture
import org.moire.ultrasonic.sync.SyncMode
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [28])
class RatingManagerTest {
    private lateinit var f: OverlayFixture
    private val active: MusicService = mock()
    private val other: MusicService = mock()
    private val factory: MusicServiceFactory = mock {
        on { getMusicService() } doReturn active
        onBlocking { forServer(2) } doReturn MusicServiceFactory.ServerService(other, mock())
    }
    private val stars: LocalStars = mock()

    @Before
    fun setUp() {
        f = OverlayFixture()
    }

    @After
    fun tearDown() = f.close()

    private fun manager(offline: Boolean = false) = RatingManager(
        factory,
        stars,
        lazy { f.ratings },
        lazy { f.source },
        activeServerId = { 1 },
        isOffline = { offline }
    )

    private fun track(server: Int, id: String = "s1", title: String? = "Song One") = Track(
        id = id,
        serverId = server,
        title = title,
        artist = "The Band",
        album = "First Album",
        duration = 181
    )

    @Test
    fun `sync off sends straight to the song's own server, not the active one`() {
        f.config(2, SyncMode.OFF)
        val ok = manager().process(RatingUpdate("s1", StarRating(5, 4f), track = track(2)))
        ok.shouldBeTrue()
        verify(other).setRating("s1", 4)
        verify(active, never()).setRating(any(), any())
        f.dao.allOps().size shouldBeEqualTo 0
    }

    @Test
    fun `sync off on the active server keeps the old direct call`() {
        f.config(1, SyncMode.OFF)
        manager().process(RatingUpdate("s1", HeartRating(true), track = track(1))).shouldBeTrue()
        verify(active).star("s1")
        f.dao.allOps().size shouldBeEqualTo 0
    }

    @Test
    fun `a failed direct send reports failure so the toast still shows`() {
        f.config(1, SyncMode.OFF)
        whenStarThrows()
        manager().process(RatingUpdate("s1", HeartRating(true), track = track(1))).shouldBeFalse()
    }

    private fun whenStarThrows() {
        org.mockito.kotlin.whenever(active.star(anyOrNull(), anyOrNull(), anyOrNull()))
            .doThrow(RuntimeException("offline"))
    }

    @Test
    fun `sync on saves in the overlay and queues the change, no direct call`() {
        f.config(1, SyncMode.MIRROR)
        manager().process(RatingUpdate("s1", StarRating(5, 3f), track = track(1))).shouldBeTrue()
        verify(active, never()).setRating(any(), any())
        f.dao.allOps().single().payload shouldBeEqualTo "3"
    }

    @Test
    fun `sync on in offline mode falls back to the old path`() {
        f.config(1, SyncMode.MIRROR)
        manager(offline = true).process(
            RatingUpdate("s1", StarRating(5, 3f), track = track(1))
        ).shouldBeTrue()
        verify(active).setRating("s1", 3)
        f.dao.allOps().size shouldBeEqualTo 0
    }

    @Test
    fun `a song with nothing to key on falls back to the direct call`() {
        f.config(1, SyncMode.MIRROR)
        val blank = Track(id = "s9", serverId = 1)
        manager().process(RatingUpdate("s9", StarRating(5, 2f), track = blank)).shouldBeTrue()
        verify(active).setRating("s9", 2)
    }

    @Test
    fun `an SD song takes a five star rating in the overlay`() {
        val sd = Track(
            id = "local-sd:1234-ABCD:77",
            title = "Card Song",
            artist = "The Band",
            album = "First Album",
            duration = 200,
            path = "/storage/1234-ABCD/Music/card.mp3"
        )
        manager().process(RatingUpdate(sd.id, StarRating(5, 4f), track = sd)).shouldBeTrue()
        val key = f.dao.link("SD", "1234-ABCD", sd.path!!)!!.trackKey
        f.dao.state(key)!!.rating shouldBeEqualTo 4
        verify(active, never()).setRating(any(), any())
    }

    @Test
    fun `an SD heart still goes to the old store and the overlay`() {
        val sd = Track(
            id = "local-sd:1234-ABCD:77",
            title = "Card Song",
            artist = "The Band",
            album = "First Album",
            path = "/storage/1234-ABCD/Music/card.mp3"
        )
        manager().process(RatingUpdate(sd.id, HeartRating(true), track = sd)).shouldBeTrue()
        verify(stars).set(sd.id, true)
        val key = f.dao.link("SD", "1234-ABCD", sd.path!!)!!.trackKey
        f.dao.state(key)!!.starred.shouldBeTrue()
    }

    @Test
    fun `an SD five star without a track cannot be saved`() {
        manager().process(RatingUpdate("local-sd:v:1", StarRating(5, 4f))).shouldBeFalse()
        f.dao.allOps().isEmpty().shouldBeTrue()
        f.dao.state("x").shouldBeNull()
    }
}
