/*
 * PhoneCopiesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.data

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.mock
import org.moire.ultrasonic.domain.Track

class PhoneCopiesTest {
    @get:Rule
    val folder = TemporaryFolder()

    private val song =
        Track(id = "s1", title = "Still Alive", artist = "GLaDOS", album = "Portal", duration = 176)

    private fun find(
        track: Track,
        path: String = folder.newFile().path,
        on: Boolean = true
    ): String? {
        val entry = SdCardTrackEntry(
            mediaStoreId = 1, volumeName = "v", path = path, title = "still alive ",
            artist = "Glados", album = "portal", genre = null, trackNumber = null,
            discNumber = null, duration = 178, size = 1
        )
        val dao =
            mock<SdCardLibraryDao> { on { tracksByAlbumName("portal") } doReturn listOf(entry) }
        return PhoneCopies(dao, { true }) { on }.find(track)
    }

    @Test
    fun `the same song is found whatever its capitals`() {
        val path = folder.newFile("a.mp3").path
        find(song, path) shouldBeEqualTo path
    }

    @Test
    fun `another version, a missing file and the switch give none`() {
        find(song.copy(duration = 240)).shouldBeNull()
        find(song.copy(duration = null)).shouldBeNull()
        find(song.copy(artist = "Someone")).shouldBeNull()
        find(song, "/nowhere/a.mp3").shouldBeNull()
        find(song, on = false).shouldBeNull()
    }
}
