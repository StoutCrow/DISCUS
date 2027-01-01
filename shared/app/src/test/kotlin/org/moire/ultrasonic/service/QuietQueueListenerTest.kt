package org.moire.ultrasonic.service

import androidx.media3.common.MediaMetadata
import androidx.media3.common.Player
import androidx.media3.common.Timeline
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertThrows
import org.junit.Test
import org.mockito.kotlin.any
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.doThrow
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.verify

class QuietQueueListenerTest {
    private val player = mock<Player> { on { mediaMetadata } doReturn MediaMetadata.EMPTY }
    private val target = mock<Player.Listener>()
    private val listener = QuietQueueListener.of(target, player)

    @Test
    fun `a length that became known is not a new queue`() {
        listener.onTimelineChanged(Timeline.EMPTY, Player.TIMELINE_CHANGE_REASON_SOURCE_UPDATE)
        verify(target, never()).onTimelineChanged(any(), any())
        verify(target).onMediaMetadataChanged(MediaMetadata.EMPTY)
    }

    @Test
    fun `a changed queue and everything else gets through`() {
        listener.onTimelineChanged(Timeline.EMPTY, Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED)
        listener.onIsPlayingChanged(true)
        verify(target)
            .onTimelineChanged(Timeline.EMPTY, Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED)
        verify(target).onIsPlayingChanged(true)
    }

    @Test
    fun `it is equal to itself only and passes failures on`() {
        assertEquals(listener, listener)
        assertNotEquals(listener, QuietQueueListener.of(target, player))
        val failing = mock<Player.Listener> {
            on { onIsPlayingChanged(any()) } doThrow IllegalStateException("no")
        }
        assertThrows(IllegalStateException::class.java) {
            QuietQueueListener.of(failing, player).onIsPlayingChanged(true)
        }
    }
}
