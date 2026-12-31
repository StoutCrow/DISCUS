/*
 * SongMixTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.util.concurrent.TimeUnit
import kotlin.random.Random
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track

class SongMixTest {
    private val seed = song("seed", "A", "Indie Rock", 2010)

    private fun song(id: String, artist: String, genre: String? = null, year: Int? = null) =
        Track(id = id, title = id, artist = artist, album = "x", genre = genre, year = year)

    private fun pick(songs: List<Track>, wish: MixWish = MixWish(listOf(seed))) =
        SongMix(wish, songs, Random(1)).pick().map { it.id }

    private fun play(track: Track, at: Long) = PlayRow(
        at, trackKey(track), track.id, 0, track.title, track.artist, null, track.album,
        null, null, null, null, null, null, 0
    )

    @Test
    fun `it says why a song is in`() {
        val far = song("far", "C", "Jazz", 1960)
        val songs = listOf(
            song("same", "A", "Indie Rock", 2011),
            song("close", "B", "Alt. Rock", 1980),
            far
        )
        val mix = SongMix(
            MixWish(listOf(seed), similar = setOf(SongMix.keyOf(far))),
            songs,
            Random(1)
        )
        mix.pick()
        assertEquals(
            mapOf(
                "same" to listOf(
                    MixReason(MixReason.Kind.ARTIST),
                    MixReason(MixReason.Kind.GENRE, "Indie Rock"),
                    MixReason(MixReason.Kind.YEAR, "2011")
                ),
                "close" to listOf(MixReason(MixReason.Kind.CLOSE_GENRE, "Alt. Rock")),
                "far" to listOf(MixReason(MixReason.Kind.SERVER))
            ),
            mix.reasons
        )
    }

    @Test
    fun `only songs that have something to do with it are in`() {
        val picks = pick(
            listOf(
                song("rock", "B", "Alt. Rock"),
                song("jazz", "C", "Jazz"),
                song("untagged", "D"),
                song("own", "A", "Jazz")
            )
        )
        assertEquals(setOf("rock", "own"), picks.toSet())
    }

    @Test
    fun `the server and the history can tie another genre to it`() {
        val far = song("far", "C", "Jazz")
        val heard = song("heard", "D", "Folk")
        val history = MixHistory(listOf(play(seed, 1_000), play(heard, 200_000)), 1_000_000_000_000)
        val wish = MixWish(listOf(seed), similar = setOf(SongMix.keyOf(far)), heard = history)
        val picks = pick(listOf(far, heard, song("other", "E", "Pop")), wish)
        assertEquals(setOf("far", "heard"), picks.toSet())
    }

    @Test
    fun `songs of another sitting are not played together`() {
        val later = song("later", "D", "Folk")
        val hours = TimeUnit.HOURS.toMillis(5)
        val history = MixHistory(listOf(play(seed, 0), play(later, hours)), hours)
        assertFalse(trackKey(later) in history.together(listOf(seed)))
    }

    @Test
    fun `no artist takes over while there are others`() {
        val songs = (1..30).map { song("b$it", "B", "Indie Rock") } +
            (1..20).map { song("c$it", "C$it", "Indie Rock") }
        val picks = pick(songs)
        assertEquals(24, picks.size)
        assertEquals(4, picks.count { it.startsWith("b") })
        assertFalse(picks.zipWithNext().any { (a, b) -> a[0] == 'b' && b[0] == 'b' })
    }

    @Test
    fun `more by the same artists beats a handful`() {
        assertEquals(20, pick((1..30).map { song("b$it", "B", "Indie Rock") }).size)
    }

    @Test
    fun `less like this moves away from the artist and leaves the song out`() {
        val bad = song("b0", "B", "Indie Rock")
        val songs = listOf(bad) + (1..5).map { song("b$it", "B", "Indie Rock") } +
            (1..5).map { song("c$it", "C$it", "Indie Rock") }
        val picks = pick(songs, MixWish(listOf(seed), disliked = listOf(bad), count = 5))
        assertFalse("b0" in picks)
        assertEquals(5, picks.count { it.startsWith("c") })
    }

    @Test
    fun `left out songs stay out, also as another copy`() {
        val copy = song("copy", "B", "Indie Rock").copy(title = "Same", album = "single")
        val out = setOf(SongMix.keyOf(song("x", "B").copy(title = "same ")))
        assertTrue(pick(listOf(copy), MixWish(listOf(seed), exclude = out)).isEmpty())
    }

    @Test
    fun `a seed without a genre borrows that of its album`() {
        val bare = song("bare", "A")
        val songs = listOf(song("sister", "A", "Metal"), song("metal", "B", "Metal"))
        assertEquals(setOf("sister", "metal"), pick(songs, MixWish(listOf(bare))).toSet())
    }

    @Test
    fun `a song that was only just on comes later`() {
        val now = TimeUnit.DAYS.toMillis(100)
        val fresh = song("fresh", "B", "Indie Rock")
        val tired = song("tired", "C", "Indie Rock")
        val history = MixHistory(listOf(play(tired, now - 1_000)), now)
        assertEquals(1.0, history.tired(tired), 0.0)
        val wish = MixWish(listOf(seed), heard = history, count = 1)
        assertEquals(listOf("fresh"), pick(listOf(tired, fresh), wish))
    }
}
