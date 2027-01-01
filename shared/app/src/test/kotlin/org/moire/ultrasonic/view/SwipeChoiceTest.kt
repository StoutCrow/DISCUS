/*
 * SwipeChoiceTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class SwipeChoiceTest {
    private val choice = SwipeChoice().apply { playing = 5 }

    @Test
    fun `the covers follow the player when nobody touches them`() {
        assertEquals(5, choice.target())
        choice.playing = 6
        assertEquals(6, choice.target())
    }

    @Test
    fun `several quick swipes ask for one song, the last`() {
        choice.begin(5)
        choice.begin(6)
        choice.begin(7)
        assertEquals(8, choice.end(8))
    }

    @Test
    fun `the covers wait until the player reaches the chosen song`() {
        choice.begin(5)
        choice.end(6)
        choice.playing = 5
        assertNull(choice.target())
        choice.playing = 6
        assertEquals(6, choice.target())
    }

    @Test
    fun `letting go on the same cover does not undo a song change meanwhile`() {
        choice.begin(5)
        choice.playing = 6
        assertNull(choice.end(5))
        assertEquals(6, choice.target())
    }

    @Test
    fun `an unanswered swipe goes back to the player's song`() {
        choice.begin(5)
        choice.end(9)
        choice.forget()
        assertEquals(5, choice.target())
    }
}
