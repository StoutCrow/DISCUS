/*
 * RoomGuestTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import kotlin.math.abs
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** With a PC and a player that are made up, and a clock that is turned by hand. */
@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(RobolectricTestRunner::class)
@Config(application = android.app.Application::class)
class RoomGuestTest {
    /** Takes [startMs] to be heard after it is told to play. */
    private class Sound(private val now: () -> Double, private val startMs: Double) : RoomSound {
        var id: String? = null
        var next: String? = null
        var position = 0.0
        var playing = false
        var speed = 1f
        var muted = true
        var closed = false
        var cues = 0
        private var since = 0.0

        fun at(): Double {
            val gone = (now() - since).coerceAtLeast(0.0)
            return if (playing) position + gone * speed else position
        }

        private fun keep() {
            position = at()
            since = maxOf(since, now())
        }

        override fun place() = RoomSound.Place(id, at().toLong(), id != null)

        override fun cue(song: Track, next: Track?, positionMs: Long) {
            cues++
            id = song.id
            this.next = next?.id
            position = positionMs.toDouble()
            playing = false
        }

        override fun follow(next: Track?) {
            this.next = next?.id
        }

        override fun play() {
            playing = true
            since = now() + startMs
        }

        override fun pause() {
            keep()
            playing = false
        }

        override fun speed(speed: Float) {
            keep()
            this.speed = speed
        }

        override fun mute(on: Boolean) {
            muted = on
        }

        override fun close() {
            closed = true
        }
    }

    /** [ahead]: of the PC's clock. */
    private class World(val test: TestScope, private val ahead: Double = 80_000.0) : RoomLine {
        override val rooms = MutableSharedFlow<RoomLine.Said>(extraBufferCapacity = 99)
        override val here = MutableStateFlow(mapOf("pc" to "My PC"))
        val sent = mutableListOf<JSONObject>()
        val ownPlays = MutableStateFlow(true)
        var held = false
        lateinit var sound: Sound
        var startMs = 90.0
        var known: (HandoffSong) -> Boolean = { true }
        val guest = RoomGuest(
            this,
            RoomGuest.Own(
                pause = { ownPlays.value = false },
                isPlaying = ownPlays,
                find = { songs ->
                    songs.map { song ->
                        Track(id = song.title, title = song.title).takeIf { known(song) }
                    }
                },
                sound = { Sound(::now, startMs).also { sound = it } },
                open = { true }
            ),
            ::now,
            StandardTestDispatcher(test.testScheduler)
        )

        fun now() = test.currentTime.toDouble()
        fun pcNow() = now() + ahead

        override fun sendRoom(device: String, json: JSONObject): Boolean {
            if (device !in here.value) return false
            sent += json
            if (json.getString("type") == "clock") {
                val answer = JSONObject(json.toString()).put("t1", pcNow() + 5).put(
                    "t2",
                    pcNow() + 5
                )
                rooms.tryEmit(RoomLine.Said("pc", answer, now() + 10))
            }
            return true
        }

        override fun hold(on: Boolean) {
            held = on
        }

        fun say(json: String) = rooms.tryEmit(RoomLine.Said("pc", JSONObject(json), now()))

        fun play(
            zeroAt: Double,
            seq: Int = 1,
            song: String = "One",
            next: String? = "Two",
            id: String = "r"
        ) {
            val after = next?.let { ""","next":{"title":"$it","durationSec":200}""" }.orEmpty()
            say(
                """{"type":"room-play","v":1,"id":"$id","seq":$seq,"playing":true,""" +
                    """"song":{"title":"$song","durationSec":200},"zeroAtMs":$zeroAt$after}"""
            )
        }

        fun states() = sent.filter {
            it.getString("type") == "room-state"
        }.map { it.getString("state") }
        fun off(zeroAt: Double) = sound.at() - (pcNow() - zeroAt)
    }

    private fun inWorld(act: World.() -> Unit) = runTest {
        val world = World(this)
        world.guest.start()
        runCurrent()
        world.act()
        world.guest.cancel()
    }

    private fun World.wait(ms: Long) {
        test.advanceTimeBy(ms)
        test.runCurrent()
    }

    /** As the PC does: again every five seconds. */
    private fun World.keepSaying(zeroAt: Double, times: Int) = repeat(times) {
        play(zeroAt)
        wait(5_000)
    }

    @Test
    fun `it is heard only once it is in step, and stays so`() = inWorld {
        val zero = pcNow() - 30_000
        play(zero)
        wait(300)
        assertTrue(sound.muted)
        assertFalse(ownPlays.value)
        assertTrue(held)
        wait(4_700)
        keepSaying(zero, 4)
        assertFalse(sound.muted)
        assertTrue("off by ${off(zero)}", abs(off(zero)) < 15)
        assertEquals("playing", states().last())
        assertEquals(1f, sound.speed)
    }

    @Test
    fun `a jump on the PC is followed, silently until it is right`() = inWorld {
        val zero = pcNow() - 30_000
        keepSaying(zero, 3)
        val other = pcNow() - 90_000
        play(other, 2)
        wait(100)
        assertTrue(sound.muted)
        wait(4_900)
        play(other, 2)
        wait(4_000)
        assertFalse(sound.muted)
        assertTrue("off by ${off(other)}", abs(off(other)) < 15)
        // What it learned the first time made the second start right at once.
        assertEquals(2, sound.cues)
    }

    @Test
    fun `an older message changes nothing`() = inWorld {
        val zero = pcNow() - 30_000
        play(zero, 5)
        wait(5_000)
        play(zero - 50_000, 4)
        wait(3_000)
        assertTrue(abs(off(zero)) < 40)
    }

    @Test
    fun `paused is silent and in no hurry`() = inWorld {
        keepSaying(pcNow() - 30_000, 2)
        say(
            """{"type":"room-play","id":"r","seq":9,"playing":false,"song":{"title":"One"},"positionMs":40000}"""
        )
        wait(100)
        assertFalse(sound.playing)
        assertEquals("paused", states().last())
        assertEquals(40_000L, guest.positionMs())
    }

    @Test
    fun `a song this phone does not have is said so`() = inWorld {
        known = { it.title != "One" }
        play(pcNow() - 1_000)
        wait(500)
        assertEquals("no-song", states().last())
        play(pcNow() - 1_000, 2, "Two", null)
        wait(4_000)
        assertEquals("playing", states().last())
    }

    @Test
    fun `the next song may start here before the PC says so`() = inWorld {
        val zero = pcNow() - 197_500
        play(zero)
        wait(2_400)
        assertEquals("Two", sound.next)
        // As the player does by itself at the end of a song.
        sound.id = "Two"
        sound.position = 0.0
        val cues = sound.cues
        wait(200)
        assertEquals(cues, sound.cues)
    }

    @Test
    fun `leaving is said, and what was said before is not an invitation`() = inWorld {
        val zero = pcNow() - 30_000
        keepSaying(zero, 1)
        guest.leave()
        assertEquals("left", states().last())
        assertTrue(sound.closed)
        assertFalse(held)
        play(zero, 2)
        wait(100)
        assertNull(guest.view.value)
        say("""{"type":"room-end","id":"r"}""")
        wait(100)
        play(zero, 1)
        wait(100)
        assertEquals("One", guest.view.value?.play?.song?.title)
    }

    @Test
    fun `leaving without a connection is said once there is one`() = inWorld {
        play(pcNow() - 30_000)
        wait(1_000)
        here.value = emptyMap()
        wait(100)
        guest.leave()
        val before = states().size
        here.value = mapOf("pc" to "My PC")
        wait(100)
        assertEquals(before + 1, states().size)
        assertEquals("left", states().last())
    }

    @Test
    fun `it plays on for ten seconds without the PC, then is silent`() = inWorld {
        keepSaying(pcNow() - 30_000, 2)
        here.value = emptyMap()
        wait(9_000)
        assertTrue(sound.playing)
        wait(2_100)
        assertFalse(sound.playing)
        assertTrue(held)
        here.value = mapOf("pc" to "My PC")
        wait(100)
        val zero = pcNow() - 60_000
        play(zero, 9)
        wait(5_000)
        assertFalse(sound.muted)
    }

    @Test
    fun `a PC that says nothing any more has ended the room`() = inWorld {
        play(pcNow() - 30_000)
        wait(14_000)
        assertFalse(sound.closed)
        wait(3_000)
        assertTrue(sound.closed)
        assertFalse(held)
    }

    @Test
    fun `a song started on the phone takes it out of the room`() = inWorld {
        keepSaying(pcNow() - 30_000, 1)
        ownPlays.value = true
        wait(100)
        assertEquals("left", states().last())
        assertTrue(sound.closed)
    }

    @Test
    fun `buttons are only passed on`() = inWorld {
        keepSaying(pcNow() - 30_000, 1)
        guest.press("seek", 61_000)
        assertEquals("room-do", sent.last().getString("type"))
        assertEquals(61_000, sent.last().getInt("positionMs"))
        assertTrue(sound.playing)
    }

    @Test
    fun `the answer that travelled shortest counts`() {
        val clock = RoomClock()
        repeat(3) { clock.hear(0.0, 1_050.0, 1_050.0, 60.0) }
        assertNull(clock.ahead)
        clock.hear(100.0, 1_102.0, 1_102.0, 104.0)
        assertEquals(1_000.0, clock.ahead!!, 0.01)
    }
}
