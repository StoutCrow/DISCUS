/*
 * GenreListsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.adapters

import org.junit.Assert.assertEquals
import org.junit.Test
import org.moire.ultrasonic.domain.Playlist

class GenreListsTest {
    private val own = listOf(Playlist("1", "4 and up"), Playlist("2", "Genres I like"))
    private val genres = listOf("Acid Rock", "Blues", "Jazz")
        .mapIndexed { i, genre -> Playlist("g$i", "Genre - $genre") }

    @Test
    fun `playlists of genres become one row after the others`() {
        assertEquals(own + GenreLists(genres), GenreLists.fold(genres + own))
        assertEquals("Acid Rock", GenreLists.genreOf(genres.first()))
    }

    @Test
    fun `a few of them stay as they are`() {
        val few = genres.take(2) + own
        assertEquals(few, GenreLists.fold(few))
    }
}
