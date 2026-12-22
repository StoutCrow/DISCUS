package org.moire.ultrasonic.service

import androidx.media3.common.C
import androidx.media3.common.MediaItem
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.argThat
import org.mockito.kotlin.eq
import org.mockito.kotlin.inOrder
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.verify
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner

// Player.Commands.EMPTY (used by PlaybackSnapshot) triggers Android framework calls in its
// static initializer on media3 1.11+, so plain JVM android.jar stubs are not enough here.
@RunWith(RobolectricTestRunner::class)
class PlaybackQueueActionsTest {
    @Test
    fun `play shuffled replaces queue before starting a full shuffle`() = runTest {
        val playback = playback(shuffleEnabled = false)
        val actions = PlaybackQueueActions(playback)

        actions.add(
            tracks = emptyList(),
            insertionMode = QueueInsertionMode.CLEAR,
            autoPlay = true,
            shuffle = true
        )

        inOrder(playback) {
            verify(playback).setMediaItems(emptyList(), C.INDEX_UNSET, 0)
            verify(playback).setShuffleModeEnabled(true, fromStart = true)
            verify(playback).prepare()
            verify(playback).play()
        }
        verify(playback, never()).setShuffleModeEnabled(true)
    }

    @Test
    fun `play replaces queue from start when shuffle was already enabled`() = runTest {
        val playback = playback(shuffleEnabled = true)

        PlaybackQueueActions(playback).add(
            tracks = emptyList(),
            insertionMode = QueueInsertionMode.CLEAR,
            autoPlay = true
        )

        inOrder(playback) {
            verify(playback).setMediaItems(emptyList(), C.INDEX_UNSET, 0)
            verify(playback).setShuffleModeEnabled(true, fromStart = true)
            verify(playback).prepare()
            verify(playback).play()
        }
    }

    @Test
    fun `explicit start reanchors active shuffle without changing requested position`() = runTest {
        val playback = playback(shuffleEnabled = true)

        PlaybackQueueActions(playback).add(
            tracks = emptyList(),
            insertionMode = QueueInsertionMode.CLEAR,
            autoPlay = true,
            startIndex = 4,
            startPositionMs = 12_345
        )

        inOrder(playback) {
            verify(playback).setMediaItems(emptyList(), 4, 12_345)
            verify(playback).setShuffleModeEnabled(true, fromStart = false)
            verify(playback).prepare()
            verify(playback).play()
        }
    }

    @Test
    fun `regular replacement stays unshuffled when shuffle is disabled`() = runTest {
        val playback = playback(shuffleEnabled = false)

        PlaybackQueueActions(playback).add(
            tracks = emptyList(),
            insertionMode = QueueInsertionMode.CLEAR,
            autoPlay = true
        )

        verify(playback, never()).setShuffleModeEnabled(any(), any())
    }

    @Test
    fun `appending with shuffle requested does not restart shuffle from beginning`() = runTest {
        val playback = playback(shuffleEnabled = false)

        PlaybackQueueActions(playback).add(
            tracks = emptyList(),
            insertionMode = QueueInsertionMode.APPEND,
            autoPlay = false,
            shuffle = true
        )

        inOrder(playback) {
            verify(playback).addMediaItems(emptyList())
            verify(playback).setShuffleModeEnabled(true, fromStart = false)
            verify(playback).prepare()
        }
        verify(playback, never()).play()
    }

    @Test
    fun `play next without shuffle inserts immediately after current item`() = runTest {
        val playback = playback(shuffleEnabled = false, currentIndex = 2, queueSize = 5)

        PlaybackQueueActions(playback).add(
            tracks = emptyList(),
            insertionMode = QueueInsertionMode.AFTER_CURRENT,
            autoPlay = false
        )

        // insertAt = currentMediaItemIndex + 1 = 3
        verify(playback).addMediaItems(3, emptyList())
    }

    @Test
    fun `play next with shuffle inserts at correct index for QueueAwarePlayer to reorder`() =
        runTest {
            val playback = playback(shuffleEnabled = true, currentIndex = 1, queueSize = 4)

            PlaybackQueueActions(playback).add(
                tracks = emptyList(),
                insertionMode = QueueInsertionMode.AFTER_CURRENT,
                autoPlay = false
            )

            // insertAt = currentMediaItemIndex + 1 = 2; QueueAwarePlayer handles shuffle order
            verify(playback).addMediaItems(2, emptyList())
        }

    @Test
    fun `a song in a long list plays before the rest is added around it`() = runTest {
        val playback = mock<PlaybackRepository>()
        val chosen = PlaybackQueueEntry(0, MediaItem.Builder().setMediaId("s7").build())
        whenever(playback.snapshot).thenReturn(
            MutableStateFlow(PlaybackSnapshot(isPlaying = true, queueInPlayOrder = listOf(chosen)))
        )

        val toItem = { track: Track -> MediaItem.Builder().setMediaId(track.id).build() }
        PlaybackQueueActions(playback, this, toItem).add(
            tracks = (0 until 20).map { Track(id = "s$it") },
            insertionMode = QueueInsertionMode.CLEAR,
            autoPlay = true,
            startIndex = 7
        )
        testScheduler.advanceUntilIdle()
        coroutineContext[Job]?.children?.forEach { it.join() }

        val order = inOrder(playback)
        order.verify(playback).setMediaItems(argThat { ids() == names(7..11) }, eq(0), eq(0))
        order.verify(playback).play()
        order.verify(playback).addMediaItems(argThat { ids() == names(12..19) })
        order.verify(playback).addMediaItems(eq(0), argThat { ids() == names(0..6) })
    }

    @Test
    fun `with shuffle on the chosen song plays and all others are mixed after it`() = runTest {
        val playback = mock<PlaybackRepository>()
        val chosen = PlaybackQueueEntry(0, MediaItem.Builder().setMediaId("s7").build())
        val state = PlaybackSnapshot(
            isPlaying = true,
            shuffleModeEnabled = true,
            queueInPlayOrder = listOf(chosen)
        )
        whenever(playback.snapshot).thenReturn(MutableStateFlow(state))

        val toItem = { track: Track -> MediaItem.Builder().setMediaId(track.id).build() }
        PlaybackQueueActions(playback, this, toItem).add(
            tracks = (0 until 20).map { Track(id = "s$it") },
            insertionMode = QueueInsertionMode.CLEAR,
            autoPlay = true,
            startIndex = 7
        )
        coroutineContext[Job]?.children?.forEach { it.join() }

        val order = inOrder(playback)
        order.verify(playback).setMediaItems(argThat { ids().first() == "s7" }, eq(0), eq(0))
        order.verify(playback).play()
        order.verify(playback).addMediaItems(argThat { size == 15 })
        order.verify(playback).setShuffleModeEnabled(true, fromStart = false)
        verify(playback, never()).addMediaItems(any(), any())
    }

    private fun List<MediaItem>.ids() = map { it.mediaId }
    private fun names(range: IntRange) = range.map { "s$it" }

    private fun playback(
        shuffleEnabled: Boolean,
        currentIndex: Int = C.INDEX_UNSET,
        queueSize: Int = 0
    ): PlaybackRepository {
        val playback = mock<PlaybackRepository>()
        val entries = (0 until queueSize).map { i ->
            PlaybackQueueEntry(mediaItemIndex = i, mediaItem = MediaItem.EMPTY)
        }
        whenever(playback.snapshot).thenReturn(
            MutableStateFlow(
                PlaybackSnapshot(
                    shuffleModeEnabled = shuffleEnabled,
                    currentMediaItemIndex = currentIndex,
                    queueInPlayOrder = entries
                )
            )
        )
        return playback
    }
}
