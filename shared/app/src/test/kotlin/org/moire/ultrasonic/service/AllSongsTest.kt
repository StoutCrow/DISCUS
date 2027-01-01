/*
 * AllSongsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.io.IOException
import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test
import org.mockito.kotlin.any
import org.mockito.kotlin.doAnswer
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.mock
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track

class AllSongsTest {
    private fun load(page: (count: Int, offset: Int) -> List<Track>): List<Track> {
        val service = mock<MusicService> {
            on { getSongs(any(), any()) } doAnswer {
                val songs = page(it.getArgument(0), it.getArgument(1))
                MusicDirectory().apply { addAll(songs) }
            }
        }
        val factory = mock<MusicServiceFactory> { on { getMusicService() } doReturn service }
        val library = mock<UnifiedLibraryRepository> {
            on { withSdSongs(any(), any()) } doAnswer {
                it.getArgument<List<MusicDirectory.Child>>(1) + Track(id = "phone")
            }
        }
        return AllSongs(factory, library).load()
    }

    private fun tracks(range: IntRange) = range.map { Track(id = "$it") }

    @Test
    fun `every page is loaded and the phone's songs come after`() {
        val all = tracks(1..1234)
        val songs = load { count, offset -> all.drop(offset).take(count) }
        songs.map { it.id } shouldBeEqualTo all.map { it.id } + "phone"
    }

    @Test
    fun `a server that ignores the offset does not loop`() {
        load { count, _ -> tracks(1..count) }.size shouldBeEqualTo 501
    }

    @Test
    fun `a lost connection keeps what was loaded`() {
        val songs = load { count, offset ->
            if (offset > 0) throw IOException("gone")
            tracks(1..count)
        }
        songs.size shouldBeEqualTo 501
        load { _, _ -> throw IOException("gone") }.map { it.id } shouldBeEqualTo listOf("phone")
    }
}
