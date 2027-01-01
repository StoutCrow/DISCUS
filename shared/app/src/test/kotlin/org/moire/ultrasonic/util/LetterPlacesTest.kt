/*
 * LetterPlacesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import org.junit.Assert.assertEquals
import org.junit.Test

class LetterPlacesTest {
    private fun names(vararg letters: String) = letters.flatMap { l -> List(10) { "$l name $it" } }

    @Test
    fun `a letter is where its names begin`() {
        assertEquals(
            listOf(LetterPlace("#", 0), LetterPlace("A", 10), LetterPlace("B", 20)),
            LetterPlaces.of(names("12", "a", "B"))
        )
    }

    @Test
    fun `a name sorted without its article does not move a letter`() {
        val list = names("A", "B", "T").toMutableList().apply { add(12, "The Beatles") }
        assertEquals(listOf(0, 13, 21), LetterPlaces.of(list).map { it.position })
    }

    @Test
    fun `accents count as their letter and other rows are skipped`() {
        val list = listOf(null) + names("A", "É", "Z")
        assertEquals(listOf("A", "E", "Z"), LetterPlaces.of(list).map { it.letter })
        assertEquals(1, LetterPlaces.of(list).first().position)
    }

    @Test
    fun `short lists have no letters`() {
        assertEquals(emptyList<LetterPlace>(), LetterPlaces.of(listOf("A", "B", "C", "D")))
    }
}
