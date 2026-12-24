/*
 * AnalogMachineTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class AnalogMachineTest {
    @Test
    fun `the needle moves inwards over the song`() {
        val angles = listOf(0.0, 0.25, 0.5, 0.75, 1.0).map(AnalogDecks::needleAngle)
        assertEquals(angles.sorted(), angles)
        assertEquals(angles.last(), AnalogDecks.needleAngle(3.0), 0.0)
    }

    @Test
    fun `what leaves one reel is on the other`() {
        assertEquals(AnalogDecks.FULL to AnalogDecks.EMPTY, AnalogDecks.reels(0.0))
        assertEquals(AnalogDecks.EMPTY to AnalogDecks.FULL, AnalogDecks.reels(1.0))
        val (a, b) = AnalogDecks.reels(0.5)
        assertEquals(a, b, 1e-9)
    }

    @Test
    fun `every part fits on phones of all shapes, either way up`() {
        val screens = listOf(585.0, 540.0, 480.0).flatMap { listOf(270.0 to it, it to 270.0) }
        for (look in AnalogLook.entries) {
            for ((wide, high) in screens) {
                val at = MachineLayout(look, wide, high)
                val name = "$look $wide x $high"
                assertTrue(name, at.deckScale > 0.3 && at.display.height >= 90)
                val all = at.small + at.looks + at.meters +
                    listOf(at.display, at.power, at.previous, at.play, at.next)
                val screen = { it: Place ->
                    it.x >= 0 && it.y >= 0 && it.right <= wide && it.bottom <= high
                }
                assertTrue(name, all.all(screen))
                for (i in all.indices) {
                    for (j in 0 until i) assertTrue(name, apart(all[i], all[j]))
                }
            }
        }
    }

    private fun apart(a: Place, b: Place) =
        a.right <= b.x || b.right <= a.x || a.bottom <= b.y || b.bottom <= a.y

    @Test
    fun `an unknown look is vinyl`() {
        assertEquals(AnalogLook.VINYL, AnalogLook.parse("wax"))
        assertEquals(AnalogLook.CD, AnalogLook.parse("cd"))
    }
}
