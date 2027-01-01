/*
 * GenrePickerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.model

import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test
import org.moire.ultrasonic.view.SortOrder

class GenrePickerTest {
    @Test
    fun `opens only for By genre`() {
        GenrePicker.shouldShow(SortOrder.BY_GENRE, listOf("Rock")) shouldBeEqualTo true
    }

    @Test
    fun `a stale request does not open it under another sort`() {
        GenrePicker.shouldShow(SortOrder.NEWEST, listOf("Rock")) shouldBeEqualTo false
        GenrePicker.shouldShow(null, listOf("Rock")) shouldBeEqualTo false
    }

    @Test
    fun `an empty list does not open it`() {
        GenrePicker.shouldShow(SortOrder.BY_GENRE, emptyList()) shouldBeEqualTo false
    }

    @Test
    fun `dismissing falls back to the first other sort`() {
        val supported = listOf(SortOrder.BY_GENRE, SortOrder.NEWEST, SortOrder.BY_NAME)
        GenrePicker.fallbackOrder(supported) shouldBeEqualTo SortOrder.NEWEST
        GenrePicker.fallbackOrder(listOf(SortOrder.BY_GENRE)) shouldBeEqualTo null
    }
}
