/*
 * RecentSearchesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.junit.Assert.assertEquals
import org.junit.Test

class RecentSearchesTest {
    @Test
    fun `the newest comes first and only once`() {
        val list = RecentSearches.with(listOf("queen", "Beatles"), " beatles ")
        assertEquals(listOf("beatles", "queen"), list)
    }

    @Test
    fun `the start of a longer search is replaced by it`() {
        assertEquals(
            listOf("beatles", "queen"),
            RecentSearches.with(listOf("beat", "queen"), "beatles")
        )
    }

    @Test
    fun `nothing typed changes nothing and old ones drop out`() {
        val old = listOf("a1", "b2", "c3", "d4", "e5", "f6")
        assertEquals(old, RecentSearches.with(old, "  "))
        assertEquals(listOf("new") + old.dropLast(1), RecentSearches.with(old, "new"))
    }
}
