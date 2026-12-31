/*
 * QueueHandoffTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import androidx.media3.common.MediaItem
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.doThrow
import org.mockito.kotlin.eq
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.times
import org.mockito.kotlin.verify
import org.mockito.kotlin.verifyBlocking
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.domain.SearchResult
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.PlaybackProgress
import org.moire.ultrasonic.service.PlaybackQueueEntry
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.PlaybackSnapshot
import org.moire.ultrasonic.service.QueueReplacer
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.moire.ultrasonic.util.toMediaItem
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(RobolectricTestRunner::class)
@Config(application = android.app.Application::class)
class QueueHandoffTest {
    private val snapshot = MutableStateFlow(PlaybackSnapshot())
    private lateinit var playback: PlaybackRepository
    private val a = track("a", "Alpha")
    private val b = track("b", "Beta")
    private val service = mock<MusicService> {
        on { search(any()) } doReturn SearchResult(emptyList(), emptyList(), listOf(b))
    }
    private val tracks = HandoffTracks({ 3 }, { service }, { _, _ -> null }, mock<PhoneCopies>()) {
        it
    }

    private fun track(id: String, title: String) =
        Track(id, serverId = 3, title = title, artist = "X", album = "Y", duration = 100)

    private fun song(track: Track, id: String? = track.id) =
        HandoffSong(id, null, track.title!!, track.artist, track.album, track.duration)

    private fun handoff(vararg songs: HandoffSong, index: Int, playing: Boolean = true) =
        LinkMessage.Handoff("h", songs.toList(), index, 5_000, playing, LinkMessage.Repeat.OFF)

    private fun playing(track: Track, index: Int = 0) {
        val item = track.toMediaItem()
        snapshot.value = PlaybackSnapshot(
            queueInPlayOrder = listOf(PlaybackQueueEntry(0, item)),
            currentMediaItem = item,
            currentPlayOrderIndex = index,
            playWhenReady = true,
            isPlaying = true
        )
    }

    @Before
    fun setUp() {
        bootstrapTestUApp()
        playback = mock { on { this.snapshot } doReturn snapshot }
        org.mockito.kotlin.wheneverBlocking { playback.readProgress() }
            .thenReturn(PlaybackProgress(42_000, 100_000, 0))
    }

    @After
    fun tearDown() {
        UApp.instance = null
    }

    @Test
    fun `songs come from the server when its numbers mean the same there`() = runTest {
        val found = tracks.find(handoff(song(a), song(b), index = 1))
        assertEquals(listOf("a", "b"), found.map { it?.id })
        verify(service, times(1)).search(any())
    }

    @Test
    fun `numbers of another server are not used`() = runTest {
        val other = song(b, "77")
        val found = tracks.find(handoff(song(a, "76"), other, index = 1))
        // The current song is found by its name, the other one is nowhere.
        assertEquals(listOf(null, "b"), found.map { it?.id })
    }

    @Test
    fun `without the server only the phone's files are left`() = runTest {
        whenever(service.search(any())).doThrow(RuntimeException("offline"))
        assertEquals(listOf(null), tracks.find(handoff(song(b), index = 0)))
    }

    @Test
    fun `says yes once it plays, and only plays it once`() = runTest {
        var now = 0L
        val receiver = QueueReceiver(playback, QueueReplacer(playback), tracks) {
            now.also {
                now +=
                    700
            }
        }
        var result: LinkMessage.Result? = null
        val job = launch { result = receiver.take(handoff(song(a), song(b), index = 1), "PC") }
        waitFor { mockingPlayCalls() == 1 }
        assertNull(result)
        playing(b)
        job.join()
        assertEquals(LinkMessage.Result("h", true, 0), result)
        assertEquals(result, receiver.take(handoff(song(a), song(b), index = 1), "PC"))
        verifyBlocking(playback, times(1)) {
            setMediaItems(any<List<MediaItem>>(), eq(1), eq(5_700))
        }
    }

    @Test
    fun `a song that is nowhere changes nothing`() = runTest {
        val receiver = QueueReceiver(playback, QueueReplacer(playback), tracks) { 0 }
        val result = receiver.take(handoff(song(a), index = 0), "PC")
        assertEquals(LinkMessage.SONG_NOT_FOUND, result?.reason)
        verifyBlocking(playback, never()) { setMediaItems(any(), any(), any()) }
    }

    @Test
    fun `undo brings the old queue back`() = runTest {
        playing(a)
        val replacer = QueueReplacer(playback)
        replacer.replace(QueueReplacer.Start(listOf(b), 0, 0, play = false), "PC")
        assertEquals("PC", replacer.before.value?.from)
        replacer.undo()
        assertNull(replacer.before.value)
        verifyBlocking(playback) { setMediaItems(any(), eq(0), eq(42_000)) }
        verifyBlocking(playback, times(1)) { play() }
    }

    @Test
    fun `pauses here after a yes, not without an answer`() = runTest {
        playing(a)
        val answer = CompletableDeferred<LinkMessage.Result>()
        val link = mock<DeviceLink> { on { send(any(), any()) } doReturn answer }
        val sender = QueueSender(link, playback, tracks, StandardTestDispatcher(testScheduler))
        var outcome: QueueSender.Outcome? = null
        launch { outcome = sender.send("pc") }
        waitFor { sent(link) }
        advanceTimeBy(15_001)
        runCurrent()
        assertEquals(QueueSender.Outcome.NO_ANSWER, outcome)
        verify(link).cancel(eq("pc"), any())
        verifyBlocking(playback, never()) { pause() }

        answer.complete(LinkMessage.Result("h", true))
        runCurrent()
        verifyBlocking(playback) { pause() }
    }

    @Test
    fun `a late yes does not pause another song`() = runTest {
        playing(a)
        val answer = CompletableDeferred<LinkMessage.Result>()
        val link = mock<DeviceLink> { on { send(any(), any()) } doReturn answer }
        val sender = QueueSender(link, playback, tracks, StandardTestDispatcher(testScheduler))
        launch { sender.send("pc") }
        waitFor { sent(link) }
        advanceTimeBy(15_001)
        playing(b)
        answer.complete(LinkMessage.Result("h", true))
        runCurrent()
        verifyBlocking(playback, never()) { pause() }
    }

    private fun sent(link: DeviceLink) =
        org.mockito.Mockito.mockingDetails(link).invocations.any { it.method.name == "send" }

    private fun mockingPlayCalls() =
        org.mockito.Mockito.mockingDetails(playback).invocations.count { it.method.name == "play" }

    /** Some of the work happens on real threads. */
    private fun kotlinx.coroutines.test.TestScope.waitFor(done: () -> Boolean) {
        val end = System.currentTimeMillis() + 5_000
        while (!done()) {
            check(System.currentTimeMillis() < end) { "It never happened" }
            runCurrent()
            Thread.sleep(5)
        }
    }
}
