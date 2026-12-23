/*
 * DiscSpinTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import org.junit.Assert.assertEquals
import org.junit.Test

class DiscSpinTest {
    @Test
    fun `seeking turns the record as playing would`() {
        assertEquals(90f, DiscSpin.degrees(5_000, 60_000), 0.01f)
        assertEquals(-90f, DiscSpin.degrees(-5_000, 60_000), 0.01f)
    }

    @Test
    fun `a long song does not make it a blur`() {
        assertEquals(1_440f, DiscSpin.degrees(3_600_000, 3_600_000), 0.01f)
    }

    @Test
    fun `the same moment has the same angle`() {
        assertEquals(90f, DiscSpin.turnOf(5_000f), 0.01f)
        assertEquals(0f, DiscSpin.shortest(DiscSpin.turnOf(40_000f)), 0.01f)
    }

    @Test
    fun `it catches up the short way round`() {
        assertEquals(-90f, DiscSpin.shortest(270f), 0.01f)
        assertEquals(20f, DiscSpin.shortest(-340f), 0.01f)
    }

    @Test
    fun `an unknown length is safe`() {
        assertEquals(0f, DiscSpin.degrees(0, 0), 0f)
    }
}
