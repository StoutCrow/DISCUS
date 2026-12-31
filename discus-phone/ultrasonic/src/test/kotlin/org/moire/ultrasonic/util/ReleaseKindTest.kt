/*
 * ReleaseKindTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.moire.ultrasonic.domain.Album

class ReleaseKindTest {

    @Test
    fun `classifies 1 to 2 tracks as Single`() {
        val oneTrack = Album(id = "1", title = "Blue Monday", songCount = 1, duration = 450)
        val twoTracks = Album(id = "2", title = "Strawberry Fields", songCount = 2, duration = 480)

        assertEquals(ReleaseKind.SINGLE, ReleaseKind.classify(oneTrack))
        assertEquals(ReleaseKind.SINGLE, ReleaseKind.classify(twoTracks))
        assertEquals("Single", ReleaseKind.SINGLE.badge)
    }

    @Test
    fun `classifies 3 to 6 tracks under 30 min as EP`() {
        val ep = Album(id = "3", title = "Vroom Vroom", songCount = 4, duration = 15 * 60)
        assertEquals(ReleaseKind.EP, ReleaseKind.classify(ep))
        assertEquals("EP", ReleaseKind.EP.badge)
    }

    @Test
    fun `classifies 3 to 6 tracks at or over 30 min as Album`() {
        val progLp = Album(id = "4", title = "Close to the Edge", songCount = 3, duration = 38 * 60)
        assertEquals(ReleaseKind.ALBUM, ReleaseKind.classify(progLp))
        assertNull(ReleaseKind.ALBUM.badge)
    }

    @Test
    fun `classifies 7 or more tracks as Album`() {
        val lp = Album(id = "5", title = "OK Computer", songCount = 12, duration = 53 * 60)
        assertEquals(ReleaseKind.ALBUM, ReleaseKind.classify(lp))
    }

    @Test
    fun `respects explicit release-type tags over track counts`() {
        val taggedEp = Album(id = "6", title = "Long EP", songCount = 8, duration = 28 * 60)
        assertEquals(
            ReleaseKind.EP,
            ReleaseKind.classify(taggedEp, explicitTags = listOf("ep"))
        )
        assertEquals(
            ReleaseKind.SINGLE,
            ReleaseKind.classify(taggedEp, explicitTags = listOf("Single"))
        )
        assertEquals(
            ReleaseKind.LIVE,
            ReleaseKind.classify(taggedEp, explicitTags = listOf("live"))
        )
        assertEquals(
            ReleaseKind.COMPILATION,
            ReleaseKind.classify(taggedEp, explicitTags = listOf("compilation"))
        )
    }

    @Test
    fun `detects Live and Compilation from title`() {
        val live = Album(id = "7", title = "Live at Pompeii", songCount = 10, duration = 60 * 60)
        val comp = Album(id = "8", title = "Greatest Hits", songCount = 18, duration = 70 * 60)

        assertEquals(ReleaseKind.LIVE, ReleaseKind.classify(live))
        assertEquals(ReleaseKind.COMPILATION, ReleaseKind.classify(comp))
    }

    @Test
    fun `release filter matches expected release kinds`() {
        assertTrue(ReleaseFilter.ALL.matches(ReleaseKind.ALBUM))
        assertTrue(ReleaseFilter.ALL.matches(ReleaseKind.EP))
        assertTrue(ReleaseFilter.ALL.matches(ReleaseKind.SINGLE))

        assertTrue(ReleaseFilter.ALBUMS.matches(ReleaseKind.ALBUM))
        assertTrue(ReleaseFilter.ALBUMS.matches(ReleaseKind.LIVE))
        assertTrue(ReleaseFilter.ALBUMS.matches(ReleaseKind.COMPILATION))
        assertFalse(ReleaseFilter.ALBUMS.matches(ReleaseKind.EP))
        assertFalse(ReleaseFilter.ALBUMS.matches(ReleaseKind.SINGLE))

        assertTrue(ReleaseFilter.EPS.matches(ReleaseKind.EP))
        assertFalse(ReleaseFilter.EPS.matches(ReleaseKind.SINGLE))

        assertTrue(ReleaseFilter.SINGLES.matches(ReleaseKind.SINGLE))
        assertFalse(ReleaseFilter.SINGLES.matches(ReleaseKind.EP))
    }
}
