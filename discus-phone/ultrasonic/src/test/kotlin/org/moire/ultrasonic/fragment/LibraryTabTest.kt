/*
 * LibraryTabTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Test
import org.moire.ultrasonic.R

class LibraryTabTest {
    @Test
    fun `home rows come in library order, main lists first`() {
        assertEquals(
            listOf(
                "SONGS", "ALBUMS", "ARTISTS", "GENRES", "PLAYLISTS", "DISCS",
                "MOVIES", "GAMES",
                "BOOKS", "BOARD_GAMES", "TECH", "CARDS", "COLLECTIONS",
                "CONCERTS",
                "STARRED", "RANDOM", "PODCASTS", "AIR",
                "DOWNLOADS", "HISTORY", "BOOKMARKS", "SHARES", "VIDEOS"
            ),
            LibraryTab.entries.map { it.name }
        )
        assertEquals(LibraryTab.entries, LibraryTab.entries.sortedBy { it.place })
    }

    @Test
    fun `rows the server lacks are left out`() {
        val hidden = setOf(LibraryTab.PODCASTS, LibraryTab.BOOKMARKS)
        val shown = LibraryTab.arranged("", "", hidden)
        assertFalse(LibraryTab.PODCASTS in shown)
        assertFalse(LibraryTab.BOOKMARKS in shown)
        assertEquals(LibraryTab.entries.size - 2, shown.size)
    }

    @Test
    fun `saved order comes first and unnamed rows keep their default place`() {
        val order = LibraryTab.ordered("GENRES,ARTISTS,NOT_A_ROW,GENRES")
        assertEquals(listOf(LibraryTab.GENRES, LibraryTab.ARTISTS), order.take(2))
        assertEquals(LibraryTab.SONGS, order[2])
        assertEquals(LibraryTab.entries.size, order.size)
    }

    @Test
    fun `an order saved before the main lists came first still puts them first`() {
        val order = LibraryTab.ordered("RANDOM,NEWEST,FOLDERS,GENRES,ARTISTS")
        assertEquals(listOf(LibraryTab.GENRES, LibraryTab.ARTISTS), order.take(2))
        assertEquals(LibraryTab.RANDOM, order.first { it.place == LibraryTab.Place.MORE })
    }

    @Test
    fun `arranged drops rows the user or the server hides`() {
        val shown = LibraryTab.arranged(
            "ARTISTS,ALBUMS",
            LibraryTab.encode(listOf(LibraryTab.ALBUMS)),
            setOf(LibraryTab.BOOKMARKS)
        )
        assertEquals(LibraryTab.ARTISTS, shown.first())
        assertFalse(LibraryTab.ALBUMS in shown)
        assertFalse(LibraryTab.BOOKMARKS in shown)
    }

    @Test
    fun `empty settings give the default rows`() {
        assertEquals(LibraryTab.entries, LibraryTab.arranged("", "", emptySet()))
    }

    @Test
    fun `starred and random have their own empty text`() {
        assertEquals(R.string.empty_starred, LibraryTab.emptyText(starred = true, random = false))
        assertEquals(R.string.empty_random, LibraryTab.emptyText(starred = false, random = true))
        assertEquals(
            R.string.search_no_match,
            LibraryTab.emptyText(starred = false, random = false)
        )
    }
}
