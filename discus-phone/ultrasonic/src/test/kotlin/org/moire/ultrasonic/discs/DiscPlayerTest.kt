/*
 * DiscPlayerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.content.Context
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(RobolectricTestRunner::class)
class DiscPlayerTest {
    private val scope = TestScope()
    private var asleepMs = 0L
    private val history = mutableMapOf<Long, Pair<String, Long>>()
    private val server = mutableListOf<String>()
    private var paused = 0
    private val record = Disc(DiscFormat.RECORD, "The Band", "Records")
    private val tracks = listOf("a", "b", "c").map { Track(id = it, title = it, duration = 100) }

    private fun player() = DiscPlayer(
        DiscSides {
            RuntimeEnvironment.getApplication().getSharedPreferences("s", Context.MODE_PRIVATE)
        },
        DiscPlayer.Reports(
            { track, startedAt, ms -> history[startedAt] = track.id to ms },
            { track, _ -> server += track.id }
        ),
        { paused++ },
        scope,
        DiscPlayer.Clock({ scope.testScheduler.currentTime + asleepMs }) {
            scope.testScheduler.currentTime
        }
    ).apply {
        choose(record, Album(id = "1", title = "Records"))
        setSongs(tracks)
    }

    private fun pass(seconds: Int) = scope.run {
        advanceTimeBy(seconds * 1000L)
        runCurrent()
    }

    @Test
    fun `what is heard goes to the server once and into the history with all its time`() {
        val player = player()
        player.start(0)
        pass(60)
        assertEquals(1, paused)
        assertEquals(listOf("a"), server)
        player.hold()
        pass(500)
        player.resume()
        pass(41)
        assertEquals("a" to 100_000L, history[0])
        assertEquals("b", player.state.value?.song?.track?.id)
        player.hold()
        assertEquals(listOf("a"), server)
        assertEquals(1, history.values.count { it.first == "a" })
    }

    @Test
    fun `music in the app or a sleeping phone pauses the disc`() {
        val player = player()
        player.start(0)
        pass(20)
        asleepMs = 60_000
        pass(1)
        assertEquals(false to true, player.state.value?.run { running to slept })
        assertEquals(20_000L, player.positionMs())
        player.resume()
        assertEquals(true to false, player.state.value?.run { running to slept })
        pass(5)
        player.hold()
        pass(60)
        assertEquals(25_000L, player.positionMs())
    }

    @Test
    fun `the end of a side is remembered until it is forgotten`() {
        val player = player()
        player.start(0)
        pass(99)
        assertTrue(player.state.value!!.mayEnd)
        player.endSide()
        assertEquals(1, player.state.value?.index)
        assertEquals(2, player().state.value?.sides)
        player.start(0)
        assertFalse(player.state.value!!.mayEnd)
        player.hold()
        val again = player()
        again.forgetSides()
        assertEquals(1, again.state.value?.sides)
        assertEquals(1, player().state.value?.sides)
    }

    @Test
    fun `another disc takes the place of this one but the same one stays`() {
        val player = player()
        player.start(1)
        pass(3)
        player.choose(record.copy(year = 1999), Album(id = "1", title = "Records"))
        assertEquals(1, player.state.value?.index)
        player.choose(record.copy(album = "Tapes"), Album(id = "2", title = "Tapes"))
        assertNull(player.state.value)
    }
}
