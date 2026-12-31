/*
 * CarLibraryTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.moire.ultrasonic.domain.Track

class CarLibraryTest {
    private fun song(id: String, title: String, artist: String, album: String, track: Int = 1) =
        Track(id = id, title = title, artist = artist, album = album, track = track)

    private val songs = listOf(
        song("2", "Second", "The Band", "Record", 2),
        song("1", "First", "The Band", "Record", 1),
        song("3", "Don't Stop", "Others", "Live"),
        song("4", "First", "Others", "Live")
    )

    private fun find(query: String) = CarLibrary.find(query, songs).map { it.id }

    @Test
    fun `an artist plays all of their songs`() {
        assertEquals(setOf("1", "2"), find("the band").toSet())
    }

    @Test
    fun `an album plays in order`() = assertEquals(listOf("1", "2"), find("Record"))

    @Test
    fun `a song goes on with its artist`() {
        assertEquals(listOf("3", "4"), find("don't stop"))
    }

    @Test
    fun `a song or album by an artist`() {
        assertEquals(listOf("4", "3"), find("First by Others"))
        assertEquals(listOf("1", "2"), find("record by the band"))
    }

    @Test
    fun `words in any order`() = assertEquals(listOf("1"), find("band first"))

    @Test
    fun `nothing said plays anything and nonsense nothing`() {
        assertEquals(4, find(" ").size)
        assertTrue(find("no such song").isEmpty())
    }
}
