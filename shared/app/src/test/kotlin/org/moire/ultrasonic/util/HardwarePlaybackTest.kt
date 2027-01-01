/*
 * HardwarePlaybackTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class HardwarePlaybackTest {
    @Test
    fun `the visualizer gets the sound whenever it can be on screen`() {
        val allowed = RichMotionState.entries.filter {
            HardwarePlayback.resolve(wanted = true, visualizer = true, motion = it)
        }
        assertEquals(
            listOf(
                RichMotionState.SIMPLE_MODE,
                RichMotionState.TURNED_OFF,
                RichMotionState.ANDROID_OFF
            ),
            allowed
        )
    }

    @Test
    fun `without a visualizer the setting decides`() {
        RichMotionState.entries.forEach {
            assertTrue(HardwarePlayback.resolve(wanted = true, visualizer = false, motion = it))
            assertFalse(HardwarePlayback.resolve(wanted = false, visualizer = false, motion = it))
        }
    }
}
