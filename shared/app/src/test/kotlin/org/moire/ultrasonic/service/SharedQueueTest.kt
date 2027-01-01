/*
 * SharedQueueTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import kotlinx.coroutines.test.UnconfinedTestDispatcher
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.mockito.kotlin.any
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.inOrder
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.times
import org.mockito.kotlin.verify
import org.moire.ultrasonic.domain.Track

class SharedQueueTest {
    private val left = ServerQueue(
        listOf(Track("a"), Track("b"), Track("c")),
        index = 1,
        positionMs = 60_000,
        changed = "today",
        changedBy = "DiscusDesktop"
    )
    private val service = mock<MusicService> { on { getPlayQueue() } doReturn left }
    private var on = true
    private var now = 0L
    private var server = 3
    private val shared = SharedQueue(
        server = { server },
        service = { service },
        onServer = { path, _ -> "remote".takeIf { path == "/known.mp3" } },
        here = { it },
        on = { on },
        answered = { "" },
        clock = { now },
        dispatcher = UnconfinedTestDispatcher()
    )

    private fun phone(vararg ids: String, index: Int = 0, at: Long = 5_000) =
        PhoneQueue(ids.map { PhoneQueue.Song(it, 3, null) }, index, at)

    @Test
    fun `the queue another device left is looked at before it is replaced`() {
        shared.save(phone("x", "y", index = 1))

        inOrder(service) {
            verify(service).getPlayQueue()
            verify(service).savePlayQueue(listOf("x", "y"), 1, 5_000)
        }
        assertEquals(left, shared.offer.value)
    }

    @Test
    fun `while playing it is not read again each time`() {
        shared.save(phone("x"))
        now += 60_000
        shared.save(phone("x"))
        verify(service, times(1)).getPlayQueue()
        now += 600_000
        shared.save(phone("x"))
        verify(service, times(2)).getPlayQueue()
    }

    @Test
    fun `a file on the phone goes as the server's song, or not at all`() {
        val songs = listOf(
            PhoneQueue.Song("local-sd:1", 0, "/own.mp3"),
            PhoneQueue.Song("local-sd:2", 0, "/known.mp3"),
            PhoneQueue.Song("elsewhere", 4, null)
        )
        shared.save(PhoneQueue(songs, 1, 5_000))
        verify(service).savePlayQueue(listOf("remote"), 0, 5_000)
    }

    @Test
    fun `an empty queue, no server or the switch keep it from being sent`() {
        shared.save(phone())
        server = -1
        shared.save(phone("x"))
        server = 3
        on = false
        shared.save(phone("x"))
        verify(service, never()).savePlayQueue(any(), any(), any())
    }

    @Test
    fun `a song the server lacks is replaced by the one after it`() {
        val saved = SharedQueueRules.toSave(listOf("a", null, "c"), 1, 9_000)
        assertEquals(SharedQueueRules.Saved(listOf("a", "c"), 1, 0), saved)
        val last = SharedQueueRules.toSave(listOf("a", null), 1, 9_000)
        assertEquals(SharedQueueRules.Saved(listOf("a"), 0, 0), last)
    }

    @Test
    fun `only news from another device is offered`() {
        fun isNews(queue: ServerQueue, answered: String = "", loaded: String = "z", at: Long = 0) =
            SharedQueueRules.isNews(queue, answered, loaded, at)
        assertTrue(isNews(left))
        assertFalse(isNews(left.copy(changedBy = "Discus")))
        assertFalse(isNews(left, answered = "today"))
        assertFalse(isNews(left, loaded = "b", at = 58_000))
        assertTrue(isNews(left, loaded = "b", at = 10_000))
    }

    @Test
    fun `without the server only the songs on the phone are offered`() {
        val kept = SharedQueueRules.playable(left) { it.takeIf { track -> track.id != "b" } }
        assertEquals(listOf("a", "c"), kept?.tracks?.map { it.id })
        assertEquals(1, kept?.index)
        assertEquals(0L, kept?.positionMs)
        assertNull(SharedQueueRules.playable(left) { null })
    }
}
