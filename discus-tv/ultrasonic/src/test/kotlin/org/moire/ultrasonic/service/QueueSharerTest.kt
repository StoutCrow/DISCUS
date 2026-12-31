/*
 * QueueSharerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.MediaItem
import androidx.media3.common.Player
import androidx.media3.common.Timeline
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.doAnswer
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.mock
import org.robolectric.RobolectricTestRunner

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(RobolectricTestRunner::class)
class QueueSharerTest {
    private val test = TestScope(StandardTestDispatcher())
    private var playing = false
    private val order = listOf(2, 0, 1)
    private val timeline = mock<Timeline> {
        on { getFirstWindowIndex(true) } doReturn order.first()
        on { getNextWindowIndex(any(), any(), any()) } doAnswer {
            order.getOrElse(order.indexOf(it.getArgument<Int>(0)) + 1) { -1 }
        }
    }
    private val player = mock<Player> {
        on { isPlaying } doAnswer { playing }
        on { mediaItemCount } doReturn order.size
        on { getMediaItemAt(any()) } doAnswer {
            MediaItem.Builder().setMediaId("song${it.getArgument<Int>(0)}").build()
        }
        on { currentTimeline } doReturn timeline
        on { shuffleModeEnabled } doReturn true
        on { currentMediaItemIndex } doReturn 0
        on { currentPosition } doReturn 7_000
    }
    private val sent = ArrayList<PhoneQueue>()
    private val sharer = QueueSharer(test.backgroundScope, { player }, sent::add)

    @Before
    fun setUp() = Dispatchers.setMain(StandardTestDispatcher(test.testScheduler))

    @After
    fun tearDown() = Dispatchers.resetMain()

    private fun pass(ms: Long) {
        test.advanceTimeBy(ms)
        test.runCurrent()
    }

    @Test
    fun `a queue that is only restored is not sent`() {
        sharer.onChanged()
        pass(100_000)
        sharer.close()
        assertEquals(0, sent.size)
    }

    @Test
    fun `it is sent once after several changes, then every minute until the pause`() {
        playing = true
        repeat(3) { sharer.onChanged() }
        pass(QueueSharer.SETTLE_MS)
        assertEquals(1, sent.size)
        pass(QueueSharer.REPEAT_MS)
        assertEquals(2, sent.size)

        playing = false
        sharer.onChanged()
        pass(QueueSharer.SETTLE_MS)
        assertEquals(3, sent.size)
        pass(10 * QueueSharer.REPEAT_MS)
        sharer.close()
        assertEquals(3, sent.size)
    }

    @Test
    fun `closing while playing sends the last place`() {
        playing = true
        sharer.onChanged()
        sharer.close()
        assertEquals(1, sent.size)
    }

    @Test
    fun `the songs go in the order they play`() {
        playing = true
        sharer.onChanged()
        pass(QueueSharer.SETTLE_MS)
        assertEquals(listOf("song2", "song0", "song1"), sent.single().songs.map { it.id })
        assertEquals(1, sent.single().index)
        assertEquals(7_000L, sent.single().positionMs)
    }
}
