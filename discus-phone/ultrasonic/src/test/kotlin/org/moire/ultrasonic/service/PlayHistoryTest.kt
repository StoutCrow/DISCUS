package org.moire.ultrasonic.service

import kotlinx.coroutines.test.UnconfinedTestDispatcher
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.mockito.kotlin.any
import org.mockito.kotlin.argumentCaptor
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.times
import org.mockito.kotlin.verify
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.domain.Track

class PlayHistoryTest {
    private val dao = mock<OverlayDao>()
    private var now = 1_000_000L
    private val shared = SharedHistory(dao, { null }, dispatcher = UnconfinedTestDispatcher())
    private val history = PlayHistory(dao, { 7 }, shared, { now }, UnconfinedTestDispatcher())
    private val song = Track(id = "a", title = "Song", artist = "Band", duration = 200)

    @Test
    fun `a song that played half is kept, with the time it really played`() {
        history.onTrackChanged(song, playing = true)
        now += 120_000
        history.onPlayingChanged(false)
        now += 500_000
        history.onPlayingChanged(true)
        now += 80_000
        history.onTrackChanged(null, playing = false)

        val rows = argumentCaptor<PlayRow>()
        verify(dao, times(2)).putPlay(rows.capture())
        // The pause and the end write the same listen.
        assertEquals(setOf(1_000_000L), rows.allValues.map { it.startedAt }.toSet())
        assertEquals(200_000L, rows.lastValue.playedMs)
        assertEquals(7, rows.lastValue.serverId)
        assertEquals("a", rows.lastValue.toTrack().id)
    }

    @Test
    fun `a song that was skipped is not kept`() {
        history.onTrackChanged(song, playing = true)
        now += 60_000
        history.onTrackChanged(Track(id = "b"), playing = true)
        verify(dao, never()).putPlay(any())
    }

    @Test
    fun `at twice the speed half a song takes a quarter of its length`() {
        history.onTrackChanged(song, playing = true)
        history.onSpeedChanged(2f)
        now += 51_000
        history.onTrackChanged(null, playing = false)
        verify(dao).putPlay(any())
    }

    @Test
    fun `the wait for a scrobble follows the speed`() {
        val tracker = ScrobbleTracker()
        tracker.start("a", 200_000, 0, playing = true)
        tracker.setSpeed(2f, 20_000)
        assertEquals(40_000L, tracker.msUntilDue(20_000))
        assertEquals(100_000L, tracker.playedMs(60_000))
        assertTrue(tracker.takeDue(60_000))
    }

    @Test
    fun `the most played come first and each song is recent once`() {
        val stats = ListeningStats(
            listOf(
                play(1, "a", "Band"),
                play(2, "b", "Other"),
                play(3, "a", "band "),
                play(4, "c", null)
            )
        )
        assertEquals(4, stats.songs)
        assertEquals(400L, stats.playedMs)
        assertEquals("a", stats.topSongs.first().play.trackKey)
        assertEquals(2, stats.topSongs.first().plays)
        assertEquals(listOf(2, 1), stats.topArtists.map { it.plays })
        assertEquals(listOf("c", "a", "b"), stats.recent.map { it.trackKey })
    }

    private fun play(at: Long, key: String, artist: String?) = PlayRow(
        startedAt = at,
        trackKey = key,
        trackId = key,
        serverId = 1,
        title = key,
        artist = artist,
        artistId = null,
        album = null,
        albumId = null,
        parent = null,
        coverArt = null,
        path = null,
        suffix = null,
        durationSec = 1,
        playedMs = 100
    )
}
