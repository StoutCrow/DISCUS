/*
 * LibraryNavigationTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import org.junit.Assert.assertNotEquals
import org.junit.Test

class LibraryNavigationTest {
    @Test
    fun `every row under More opens a page`() {
        LibraryTab.entries.filter { it.place == LibraryTab.Place.MORE }.forEach {
            assertNotEquals(0, LibraryNavigation.pageOf(it).actionId)
        }
    }
}
