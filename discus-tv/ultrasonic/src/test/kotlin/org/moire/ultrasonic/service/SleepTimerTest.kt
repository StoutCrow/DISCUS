/*
 * SleepTimerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test

class SleepTimerTest {
    @Test
    fun `counts down and stops at zero`() {
        val timer = SleepTimer()
        timer.startMinutes(15, nowMs = 1_000)
        timer.state.value.remainingMs shouldBeEqualTo 900_000L
        timer.tick(1_000 + 600_000, null).stopNow.shouldBeFalse()
        timer.state.value.remainingMs shouldBeEqualTo 300_000L
        timer.tick(1_000 + 900_000, null).stopNow.shouldBeTrue()
        timer.isActive.shouldBeFalse()
        timer.state.value.mode shouldBeEqualTo SleepTimer.Mode.OFF
    }

    @Test
    fun `volume fades over the last ten seconds`() {
        val timer = SleepTimer()
        timer.startMinutes(15, 0)
        val end = 900_000L
        timer.tick(end - 20_000, null).fade shouldBeEqualTo 1f
        timer.tick(end - 10_000, null).fade shouldBeEqualTo 1f
        timer.tick(end - 5_000, null).fade shouldBeEqualTo 0.5f
        timer.tick(end - 1_000, null).fade shouldBeEqualTo 0.1f
    }

    @Test
    fun `end of track fades with the song and stops when it ends`() {
        val timer = SleepTimer()
        timer.startEndOfTrack()
        timer.state.value.mode shouldBeEqualTo SleepTimer.Mode.END_OF_TRACK
        timer.tick(0, trackRemainingMs = 120_000).fade shouldBeEqualTo 1f
        timer.tick(0, trackRemainingMs = 2_500).fade shouldBeEqualTo 0.25f
        timer.tick(0, trackRemainingMs = 120_000).stopNow.shouldBeFalse()
        timer.onTrackEnded().shouldBeTrue()
        timer.isActive.shouldBeFalse()
        timer.onTrackEnded().shouldBeFalse()
    }

    @Test
    fun `end of track asks the player to pause at the song end, not at the next song`() {
        val timer = SleepTimer()
        timer.stopsAtTrackEnd.shouldBeFalse()
        timer.startEndOfTrack()
        timer.stopsAtTrackEnd.shouldBeTrue()
        // The stop comes from the player pausing at the end of the item, never from a tick
        // (a tick at 0 ms left would race the gapless start of the next song).
        timer.tick(0, trackRemainingMs = 0).stopNow.shouldBeFalse()
        timer.tick(0, trackRemainingMs = 0).fade shouldBeEqualTo 0f
        timer.onTrackEnded().shouldBeTrue()
        timer.stopsAtTrackEnd.shouldBeFalse()
        timer.startMinutes(15, 0)
        timer.stopsAtTrackEnd.shouldBeFalse()
    }

    @Test
    fun `cancel clears everything and an idle timer does nothing`() {
        val timer = SleepTimer()
        timer.tick(0, 1_000).fade shouldBeEqualTo 1f
        timer.startMinutes(30, 0)
        timer.cancel()
        timer.tick(10_000_000, null).stopNow.shouldBeFalse()
        timer.state.value shouldBeEqualTo SleepState()
    }

    @Test
    fun `countdown text rounds up`() {
        SleepTimer.format(125_000) shouldBeEqualTo "2:05"
        SleepTimer.format(59_001) shouldBeEqualTo "1:00"
        SleepTimer.format(0) shouldBeEqualTo "0:00"
    }
}
