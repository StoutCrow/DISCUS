/*
 * LockPlayerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class LockPlayerTest {
    private val minute = 60_000L

    @Test
    fun `only music paused long ago makes room for the lock screen`() {
        assertFalse(LockPlayer.isStale(playing = true, darkSince = 1, now = 60 * minute))
        assertFalse(LockPlayer.isStale(playing = false, darkSince = 1, now = 5 * minute))
        assertTrue(LockPlayer.isStale(playing = false, darkSince = 1, now = 11 * minute))
        assertFalse(LockPlayer.isStale(playing = false, darkSince = 0, now = 60 * minute))
    }
}
