/*
 * PlayedClockTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import org.junit.Assert.assertEquals
import org.junit.Test

class PlayedClockTest {
    private var time = 1_000L
    private val clock = PlayedClock { time }

    @Test
    fun `it stands still while the music does`() {
        time += 500
        assertEquals(0.0, clock.now(), 0.0)
        clock.run(true)
        time += 300
        assertEquals(300.0, clock.now(), 0.0)
        clock.run(false)
        time += 5_000
        assertEquals(300.0, clock.now(), 0.0)
        clock.run(true)
        clock.run(true)
        time += 200
        assertEquals(500.0, clock.now(), 0.0)
    }
}
