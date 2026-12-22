/*
 * LibraryNavigationTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import androidx.core.os.bundleOf
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.R
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class LibraryNavigationTest {
    @Test
    fun `main lists have a section`() {
        val tracks = R.id.trackCollectionFragment
        assertEquals(
            listOf(
                LibraryTab.ARTISTS,
                LibraryTab.ALBUMS,
                LibraryTab.GENRES,
                LibraryTab.SONGS,
                LibraryTab.STARRED
            ),
            listOf(
                LibraryNavigation.sectionOf(R.id.artistListFragment, null),
                LibraryNavigation.sectionOf(R.id.albumListFragment, bundleOf("byArtist" to false)),
                LibraryNavigation.sectionOf(R.id.selectGenreFragment, null),
                LibraryNavigation.sectionOf(tracks, bundleOf("getSongs" to true)),
                LibraryNavigation.sectionOf(tracks, bundleOf("getStarred" to true))
            )
        )
    }

    @Test
    fun `one artist, one album and other screens have none`() {
        assertNull(
            LibraryNavigation.sectionOf(R.id.albumListFragment, bundleOf("byArtist" to true))
        )
        assertNull(
            LibraryNavigation.sectionOf(R.id.trackCollectionFragment, bundleOf("isAlbum" to true))
        )
        assertNull(LibraryNavigation.sectionOf(R.id.playerFragment, null))
    }
}
