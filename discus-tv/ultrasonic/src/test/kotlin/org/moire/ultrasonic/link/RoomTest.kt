/*
 * RoomTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class RoomTest {
    @Test
    fun `the number matches Discus Desktop's sums`() {
        val tvNonce = ByteArray(16) { (it + 1).toByte() }
        val number = TvPairing.number(
            byteArrayOf(1, 2, 3),
            ByteArray(16),
            tvNonce,
            "tv-1",
            "Living room"
        )
        assertEquals("770308", number)
        assertEquals("Xfur7t8xi_M8CSfEPXYw9RuC81F0AwE1T6PX_FHwEy4", TvPairing.commit(tvNonce))
    }

    @Test
    fun `the clock takes the answer with the shortest trip of the last minute`() {
        val clock = RoomClock()
        assertNull(clock.ahead)
        clock.add(0.0, 1005.0, 1005.0, 10.0)
        clock.add(100.0, 1200.0, 1200.0, 300.0) // a slow one
        assertEquals(1000.0, clock.ahead!!, 0.001)
        clock.add(70_000.0, 72_020.0, 72_020.0, 70_040.0) // the good one is too old now
        assertEquals(2000.0, clock.ahead!!, 0.001)
    }

    @Test
    fun `it nudges when a little off and seeks when far off`() {
        assertEquals(RoomRules.Step.Speed(1f), RoomRules.step(10))
        assertEquals(RoomRules.Step.Speed(RoomRules.SLOWER), RoomRules.step(50))
        assertEquals(RoomRules.Step.Speed(RoomRules.FASTER), RoomRules.step(-50))
        assertEquals(RoomRules.Step.Seek, RoomRules.step(-200))
    }

    private class Deck : RoomDeck {
        val did = ArrayList<String>()
        var at = 0L

        /** When given, the position moves by it once playing, [lateMs] after play(). */
        var time: (() -> Long)? = null
        var lateMs = 0L
        private var since = 0L
        override var playing = false
        override var onNext = false
        override var ours = true
        override suspend fun load(song: HandoffSong, next: HandoffSong?): Boolean {
            did += "load ${song.title}"
            return song.title != "Missing"
        }

        override suspend fun follow(next: HandoffSong?) {
            did += "follow"
        }

        override suspend fun positionMs(): Long {
            val clock = time ?: return at
            return if (playing) at + (clock() - since - lateMs).coerceAtLeast(0) else at
        }

        override suspend fun seek(positionMs: Long) {
            at = positionMs
        }

        override suspend fun play() {
            playing = true
            since = time?.invoke() ?: 0L
            did += "play"
        }

        override suspend fun pause() {
            at = positionMs()
            playing = false
        }

        override suspend fun speed(speed: Float) = Unit
        override suspend fun restore() {
            did += "restore"
        }
    }

    private val sent = ArrayList<LinkMessage>()
    private fun states() = sent.filterIsInstance<LinkMessage.RoomState>()

    private fun TestScope.follower(deck: Deck): RoomFollower {
        val follower = RoomFollower(backgroundScope, deck) { testScheduler.currentTime.toDouble() }
        follower.joined("PC") {
            sent += it
            if (it is LinkMessage.Clock) {
                follower.hear("PC", it.copy(t1 = it.t0, t2 = it.t0))
            }
            true
        }
        return follower
    }

    private fun play(seq: Long, title: String = "One", id: String = "r") = LinkMessage.RoomPlay(
        id,
        seq,
        true,
        HandoffSong(null, null, title, "A", "B", 200),
        zeroAtMs = 0.0
    )

    @Test
    fun `it starts on time and gives the queue back when the PC ends the room`() = runTest {
        val deck = Deck()
        val follower = follower(deck)
        follower.hear("PC", play(1))
        advanceTimeBy(1_500)
        assertEquals(listOf("load One", "play"), deck.did)
        assertTrue(RoomMode.on)
        follower.hear("PC", LinkMessage.RoomEnd("r"))
        advanceTimeBy(100)
        assertEquals("restore", deck.did.last())
        assertNull(follower.with.value)
    }

    @Test
    fun `an older message is ignored and silence ends the room`() = runTest {
        val deck = Deck()
        val follower = follower(deck)
        follower.hear("PC", play(5))
        follower.hear("PC", play(4, "Two"))
        advanceTimeBy(1_000)
        assertEquals(listOf("load One", "play"), deck.did)
        advanceTimeBy(15_500)
        assertNull(follower.with.value)
    }

    @Test
    fun `after leaving it ignores that room but not a new one`() = runTest {
        val deck = Deck()
        val follower = follower(deck)
        follower.hear("PC", play(1))
        advanceTimeBy(1_000)
        follower.leave()
        advanceTimeBy(100)
        assertEquals("left", states().last().state)
        follower.hear("PC", play(2))
        advanceTimeBy(100)
        assertNull(follower.with.value)
        follower.hear("PC", play(1, id = "s"))
        advanceTimeBy(100)
        assertEquals("PC", follower.with.value)
    }

    @Test
    fun `a device that starts late learns it and stops correcting`() = runTest {
        val deck = Deck().apply {
            time = { testScheduler.currentTime }
            lateMs = 250
        }
        val follower = follower(deck)
        repeat(8) {
            follower.hear("PC", play(it + 1L))
            advanceTimeBy(5_000)
        }
        // The first start, one correction for being late, and then it stays.
        assertEquals(2, deck.did.count { it == "play" })
        assertTrue(kotlin.math.abs(states().last().offMs) <= RoomRules.CLOSE_MS)
    }

    @Test
    fun `a song that is not here is told and stays silent`() = runTest {
        val deck = Deck()
        follower(deck).hear("PC", play(1, "Missing"))
        advanceTimeBy(1_000)
        assertEquals("no-song", states().last().state)
        assertEquals(listOf("load Missing"), deck.did)
    }
}
