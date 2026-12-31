/*
 * VisualTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.visual

import org.junit.Assert.assertEquals
import org.junit.Test
import org.moire.ultrasonic.view.RingStyle

class VisualTest {
    @Test
    fun theStylesAreThoseOfEveryDiscusInTheSameOrder() = assertEquals(
        listOf(
            "grooves", "orbit", "landscape", "ink", "aurora",
            "ripples", "pixels", "particles", "bars"
        ),
        Visual.entries.map { it.key }
    )

    @Test
    fun whatWasSavedBeforeStillMeansSomething() {
        RingStyle.entries.forEach { assertEquals(it, Visual.parse(it.key).ring) }
        assertEquals(Visual.RIPPLES, Visual.parse("waves"))
        assertEquals(Visual.GROOVES, Visual.parse("lava lamp"))
    }

    @Test
    fun theListGoesRound() {
        assertEquals(Visual.GROOVES, Visual.BARS.step(1))
        assertEquals(Visual.BARS, Visual.GROOVES.step(-1))
    }
}
