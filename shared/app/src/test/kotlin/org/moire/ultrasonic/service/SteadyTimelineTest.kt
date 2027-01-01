/*
 * SteadyTimelineTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.content.Context
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.Player
import androidx.media3.common.Timeline
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.SinglePeriodTimeline
import androidx.test.core.app.ApplicationProvider
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotSame
import org.junit.Assert.assertSame
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SteadyTimelineTest {
    private lateinit var player: ExoPlayer
    private lateinit var queue: QueueAwarePlayer

    private fun item(id: Int) = MediaItem.Builder()
        .setMediaId("track-$id").setUri("https://example.com/$id.mp3").build()

    private fun song(item: MediaItem, lengthUs: Long) =
        SinglePeriodTimeline(lengthUs, true, false, false, null, item)

    @Before
    fun setUp() {
        player = ExoPlayer.Builder(ApplicationProvider.getApplicationContext<Context>()).build()
        queue = QueueAwarePlayer(player)
        queue.setMediaItems((0 until SONGS).map(::item))
    }

    @After
    fun tearDown() = player.release()

    @Test
    fun `a length that becomes known keeps the object and is told by it`() {
        val item = item(0)
        val steady = SteadyTimeline.of(song(item, C.TIME_UNSET))

        assertSame(steady, steady.follow(song(item, LENGTH_US)))
        assertEquals(LENGTH_US, steady.getWindow(0, Timeline.Window()).durationUs)
    }

    @Test
    fun `another song makes a new object and leaves the old one as it was`() {
        val steady = SteadyTimeline.of(song(item(0), LENGTH_US))

        assertNotSame(steady, steady.follow(song(item(1), LENGTH_US)))
        assertEquals("track-0", steady.getWindow(0, Timeline.Window()).mediaItem.mediaId)
    }

    @Test
    fun `the player gives the same object until its queue changes`() {
        val first = queue.currentTimeline
        queue.seekTo(2, 0)
        assertSame(first, queue.currentTimeline)

        queue.removeMediaItem(1)
        val removed = queue.currentTimeline
        assertNotSame(first, removed)
        assertEquals(SONGS - 1, removed.windowCount)

        queue.moveMediaItem(0, 1)
        assertNotSame(removed, queue.currentTimeline)
    }

    @Test
    fun `a new play order makes a new object`() {
        queue.shuffleFromStart()
        queue.restoreShuffleOrder(intArrayOf(0, 1, 2, 3))
        val before = queue.currentTimeline
        queue.restoreShuffleOrder(intArrayOf(3, 1, 0, 2))

        val after = queue.currentTimeline
        assertNotSame(before, after)
        assertEquals(1, after.getNextWindowIndex(3, Player.REPEAT_MODE_OFF, true))
    }

    private companion object {
        const val SONGS = 4
        const val LENGTH_US = 200_000_000L
    }
}
