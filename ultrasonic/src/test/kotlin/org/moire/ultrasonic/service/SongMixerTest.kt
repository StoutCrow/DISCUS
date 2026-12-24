/*
 * SongMixerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.MediaItem
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.eq
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.verify
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SongMixerTest {
    private val library = (1..30).map { song("s$it", "Artist $it", "Rock") } +
        song("jazz", "J", "Jazz")
    private val queued = ArrayList<MediaItem>()
    private val state = MutableStateFlow(PlaybackSnapshot())
    private val playback = mock<PlaybackRepository>()
    private val queue = mock<PlaybackQueueActions>()
    private val radio = mock<RadioStarter>()
    private val dao = mock<OverlayDao> { on { allPlays() } doReturn emptyList() }
    private val mixer = SongMixer(
        playback,
        queue,
        radio,
        SongMixer.Sources({ library }, { emptyList() }, dao),
        SongMixer.Items(::item) { item -> library.first { it.id == item.mediaId } }
    )

    private fun song(id: String, artist: String, genre: String?) =
        Track(id = id, title = "Title $id", artist = artist, album = "x", genre = genre)

    private fun item(track: Track) = MediaItem.Builder().setMediaId(track.id).build()

    /** The first song plays; the queue changes as the real one does. */
    private fun show(current: Int = 0) {
        state.value = PlaybackSnapshot(
            queueInPlayOrder = queued.mapIndexed { i, item -> PlaybackQueueEntry(i, item) },
            currentMediaItem = queued.getOrNull(current),
            currentMediaItemIndex = current,
            currentPlayOrderIndex = current,
            isPlaying = true
        )
    }

    private fun ids() = queued.map { it.mediaId }

    @Before
    fun setUp() = runBlocking {
        whenever(playback.snapshot).thenReturn(state)
        whenever(playback.addMediaItems(any())).thenAnswer {
            queued += it.getArgument<List<MediaItem>>(0)
            show()
        }
        whenever(playback.removeMediaItem(any())).thenAnswer {
            queued.removeAt(it.getArgument(0))
            show()
        }
        queued += library.take(3).map(::item)
        show()
    }

    @Test
    fun `the song that plays goes on and the rest becomes the mix`() = runBlocking {
        val outcome = mixer.start(listOf(library[0]), replayed = true)
        assertEquals(SongMixer.Outcome.STARTED, outcome)
        assertEquals("s1", ids().first())
        assertEquals(30, ids().size)
        assertEquals(ids().distinct(), ids())
        assertFalse("jazz" in ids())
        assertTrue(mixer.isMix)
        verify(playback, never()).setMediaItems(any(), any(), any())
    }

    @Test
    fun `another song starts a new queue`() = runBlocking {
        mixer.start(listOf(library[5]), replayed = true)
        verify(queue).add(
            any(),
            eq(QueueInsertionMode.CLEAR),
            eq(true),
            any(),
            any(),
            any()
        )
        verify(playback, never()).removeMediaItem(any())
    }

    @Test
    fun `less like this takes the song out and keeps what was queued by hand`() = runBlocking {
        mixer.start(listOf(library[0]), replayed = true)
        queued.add(1, item(library.last()))
        show()
        val bad = library.first { it.id == ids()[2] }
        mixer.adjust(bad, more = false)
        assertFalse(bad.id in ids())
        assertEquals(listOf("s1", "jazz"), ids().take(2))
        assertEquals(ids().distinct(), ids())
        verify(playback, never()).seekToNext()
    }

    @Test
    fun `less like the song that plays goes on to the next`() = runBlocking {
        mixer.start(listOf(library[0]), replayed = true)
        mixer.adjust(library[0], more = false)
        verify(playback).seekToNext()
    }

    @Test
    fun `without anything like it other songs play`() = runBlocking {
        val lonely = library.last()
        whenever(radio.forSong(lonely)).thenReturn(listOf(lonely, library[1]))
        assertEquals(SongMixer.Outcome.FILLED, mixer.start(listOf(lonely), replayed = true))
        assertEquals(SongMixer.Outcome.EMPTY, mixer.start(emptyList(), replayed = true))
    }

    @Test
    fun `when nothing else fits the songs stay`() = runBlocking {
        val lonely = library.last()
        whenever(radio.forSong(lonely)).thenReturn(library.take(5))
        queued.add(0, item(lonely))
        show()
        mixer.start(listOf(lonely), replayed = true)
        assertFalse(mixer.adjust(library[1], more = false))
        assertEquals(listOf("jazz", "s1", "s3", "s4", "s5"), ids())
    }

    @Test
    fun `another queue is no mix any more`() = runBlocking {
        mixer.start(listOf(library[0]), replayed = true)
        queued.clear()
        queued += item(library.last())
        show()
        assertFalse(mixer.isMix)
    }
}
