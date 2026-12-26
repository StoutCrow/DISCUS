/*
 * AlbumExtrasModelTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.os.Looper
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.mockito.kotlin.mock
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf

@RunWith(RobolectricTestRunner::class)
class AlbumExtrasModelTest {
    @get:Rule
    val temporary = TemporaryFolder()

    @Test
    fun `a disc that was already on the shelf shows once the songs tell the album`() {
        val shelf = DiscShelf(temporary.newFolder(), DiscDevice({ "phone" }, "phone"), { null })
        shelf.own(Disc(DiscFormat.TAPE, "The Artist", "Blue"))
        val model = AlbumExtrasModel(mock(), mock(), shelf)
        val seen = ArrayList<List<DiscFormat>>()
        model.extras.observeForever { seen.add(it.owned) }
        shadowOf(Looper.getMainLooper()).idle()
        assertEquals(listOf(emptyList<DiscFormat>()), seen)

        model.load("1", "Blue", listOf(Track(id = "2", title = "Song", artist = "The Artist")))
        shadowOf(Looper.getMainLooper()).idle()
        assertEquals(listOf(DiscFormat.TAPE), seen.last())
    }
}
