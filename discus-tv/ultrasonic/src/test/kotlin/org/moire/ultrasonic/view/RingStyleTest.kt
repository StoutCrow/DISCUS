/*
 * RingStyleTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import org.junit.Assert.assertEquals
import org.junit.Test

class RingStyleTest {
    @Test
    fun `every key gives its own style`() {
        RingStyle.entries.forEach { assertEquals(it, RingStyle.parse(it.key)) }
    }

    @Test
    fun `an unknown value shows the bars`() {
        assertEquals(RingStyle.BARS, RingStyle.parse("lava lamp"))
        assertEquals(RingStyle.BARS, RingStyle.parse(null))
    }
}
