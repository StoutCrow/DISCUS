/*
 * DiscSessionTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.content.Context
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

/** The rules of Disctop's docs/real-discs.md, with a clock that the test moves. */
@RunWith(RobolectricTestRunner::class)
class DiscSessionTest {
    private var now = 1_000_000L
    private val counted = mutableListOf<DiscPlay>()
    private val rested = mutableSetOf<DiscPlay>()
    private val listener = object : DiscSession.Listener {
        override fun onCounted(play: DiscPlay) {
            counted += play
        }

        override fun onRested(play: DiscPlay) {
            rested += play
        }
    }

    private fun song(title: String, seconds: Int?) =
        Track(id = title, title = title, duration = seconds)

    /** Songs of 100 seconds named a, b, c; one number for each: its side. */
    private fun disc(vararg sides: Int) = DiscSession(
        sides.mapIndexed { i, side -> DiscSong(song("${'a' + i}", 100), side) },
        listener
    )

    private fun pass(disc: DiscSession, seconds: Int) = repeat(seconds) {
        now += 1000
        assertTrue(disc.tick(1000, now))
    }

    private val titles get() = counted.joinToString("") { it.song.track.title.orEmpty() }

    private fun played(title: String) =
        rested.filter { it.song.track.title == title }.sumOf { it.playedMs } / 1000

    @Test
    fun `a side counts its songs once and then waits for the next`() {
        val disc = disc(0, 0, 1)
        val start = now
        disc.start(0, now)
        pass(disc, 200)
        assertEquals("ab", titles)
        assertEquals(listOf(start, start + 100_000), counted.map { it.startedAt })
        assertEquals(listOf(100L, 100L), listOf(played("a"), played("b")))
        assertTrue(disc.waiting && !disc.running && !disc.finished)
        assertEquals(2, disc.index)

        pass(disc, 500) // nobody turned it over
        assertEquals("ab", titles)
        disc.start(2, now)
        pass(disc, 100)
        assertEquals("abc", titles)
        assertTrue(disc.finished && disc.waiting)
        assertEquals(0, disc.index)
    }

    @Test
    fun `a pause is not played time`() {
        val disc = disc(0)
        disc.start(0, now)
        pass(disc, 40)
        disc.hold()
        pass(disc, 300)
        assertEquals("", titles)
        assertEquals(listOf(40L, 40_000L), listOf(played("a"), disc.positionMs))
        disc.resume()
        pass(disc, 9)
        assertEquals("", titles)
        pass(disc, 2)
        assertEquals("a", titles)
    }

    @Test
    fun `moving the place never makes played time nor counts a song twice`() {
        val disc = disc(0, 0, 1)
        disc.start(0, now)
        disc.shift(95_000, now)
        pass(disc, 6) // into b
        assertEquals("", titles)
        assertEquals(1 to 1000L, disc.index to disc.positionMs)
        disc.shift(-3000, now) // and back over the edge
        assertEquals(0 to 98_000L, disc.index to disc.positionMs)
        pass(disc, 60)
        assertEquals("b", titles)
        disc.shift(-50_000, now)
        pass(disc, 80)
        assertEquals("b", titles)
        assertEquals(7L, played("a"))
        disc.shift(3_600_000, now) // never off this side
        assertEquals(1 to 100_000L, disc.index to disc.positionMs)
        disc.shift(-3_600_000, now)
        assertEquals(0 to 0L, disc.index to disc.positionMs)
    }

    @Test
    fun `a wrong pick taken back at once is the same play and a later one is not`() {
        val disc = disc(0, 0)
        disc.start(0, now)
        pass(disc, 60)
        disc.start(1, now)
        pass(disc, 5)
        disc.start(0, now)
        pass(disc, 60)
        assertEquals("a", titles)
        disc.start(1, now)
        pass(disc, 20)
        disc.start(0, now)
        pass(disc, 60)
        assertEquals("aa", titles)
    }

    @Test
    fun `the running song started again is the same play but a side again is not`() {
        val disc = disc(0)
        disc.start(0, now)
        pass(disc, 60)
        disc.start(0, now)
        assertEquals(0L, disc.positionMs)
        pass(disc, 100)
        assertEquals("a", titles)
        disc.start(0, now)
        pass(disc, 100)
        assertEquals("aa", titles)
    }

    @Test
    fun `a phone that slept pauses the disc and the gap counts for nothing`() {
        val disc = disc(0, 0)
        disc.start(0, now)
        pass(disc, 20)
        assertFalse(disc.tick(3_600_000, now + 3_600_000))
        assertFalse(disc.running)
        assertEquals(0 to 20_000L, disc.index to disc.positionMs)
        assertEquals(20L, played("a"))
        assertEquals("", titles)
    }

    @Test
    fun `a song of unknown length runs until the next one is said to start`() {
        val disc = DiscSession(
            listOf(DiscSong(song("a", null), 0), DiscSong(song("b", 100), 0)),
            listener
        )
        disc.start(0, now)
        pass(disc, 239)
        assertEquals("", titles)
        pass(disc, 61)
        assertEquals("a" to 0, titles to disc.index)
        disc.next(now)
        assertEquals(1 to 0L, disc.index to disc.positionMs)
        assertFalse(disc.hasNext)
    }

    @Test
    fun `the user marks the end of a side`() {
        // The song just ended by the clock too; it ran on a little; it was a little behind.
        for (after in listOf(100, 103, 95)) {
            val disc = disc(0, 0, 0)
            disc.start(0, now)
            pass(disc, after)
            assertTrue(disc.endSide())
            assertTrue(disc.waiting)
            assertEquals(1, disc.index)
            assertEquals(listOf(0, 1, 1), disc.songs.map { it.side })
            assertFalse(disc.endSide())
        }
    }

    @Test
    fun `marked sides are kept for as long as the album has the same songs`() {
        val context = RuntimeEnvironment.getApplication()
        val sides = DiscSides { context.getSharedPreferences("sides", Context.MODE_PRIVATE) }
        val record = Disc(DiscFormat.RECORD, "The Band", "Records")
        val tracks = listOf(song("a", 1), song("b", 1), song("c", 1))
        assertEquals(listOf(0, 0, 0), sides.songsOf(record, tracks).map { it.side })
        sides.keep(record, tracks.mapIndexed { i, track -> DiscSong(track, minOf(i, 1)) })
        assertEquals(listOf(0, 1, 1), sides.songsOf(record, tracks).map { it.side })
        assertEquals(listOf(0, 0), sides.songsOf(record, tracks.take(2)).map { it.side })
        val cd = record.copy(format = DiscFormat.CD)
        assertEquals(listOf(0, 0, 0), sides.songsOf(cd, tracks).map { it.side })
        sides.keep(record, tracks.map { DiscSong(it, 0) })
        assertEquals(listOf(0, 0, 0), sides.songsOf(record, tracks).map { it.side })
    }
}
