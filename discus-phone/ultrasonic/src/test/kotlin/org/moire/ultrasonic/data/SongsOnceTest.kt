/*
 * SongsOnceTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.data

import org.junit.Assert.assertEquals
import org.junit.Test
import org.moire.ultrasonic.domain.Track

class SongsOnceTest {
    private fun song(id: String, title: String?, album: String, seconds: Int?) =
        Track(id = id, title = title, album = album, artist = "Artist", duration = seconds)

    private fun kept(vararg songs: Track) = songsOnce(songs.toList()).map { it.id }

    @Test
    fun `a song on two albums is listed once`() = assertEquals(
        listOf("server"),
        kept(song("server", "Summer", "Pack", 297), song("phone", "summer", "Single", 298))
    )

    @Test
    fun `a longer version is another song`() = assertEquals(
        listOf("short", "live"),
        kept(song("short", "Summer", "Pack", 297), song("live", "Summer", "Live", 420))
    )

    @Test
    fun `songs without a title all stay`() = assertEquals(
        listOf("a", "b"),
        kept(song("a", null, "Pack", 100), song("b", null, "Pack", 100))
    )
}
