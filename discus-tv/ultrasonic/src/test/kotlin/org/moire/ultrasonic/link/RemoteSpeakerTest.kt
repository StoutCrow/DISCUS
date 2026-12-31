/*
 * RemoteSpeakerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.Player
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.yield
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.service.PlaybackBackend
import org.moire.ultrasonic.service.PlaybackProgress
import org.moire.ultrasonic.service.PlaybackQueueEntry
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.PlaybackSnapshot
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(application = android.app.Application::class)
class RemoteSpeakerTest {
    private class FakeVolume(var level: Int = 50) : SpeakerVolume {
        override fun get(): Int = level
        override fun set(level: Int) {
            this.level = level
        }
    }

    private class FakePlayback : PlaybackRepository {
        val actions = mutableListOf<String>()
        var progress = PlaybackProgress(12_000L, 180_000L, 100)
        private val mutableSnapshot = MutableStateFlow(PlaybackSnapshot())
        override val snapshot: StateFlow<PlaybackSnapshot> = mutableSnapshot

        fun setSnapshot(snap: PlaybackSnapshot) {
            mutableSnapshot.value = snap
        }

        override suspend fun prepare() {
            actions += "prepare"
        }

        override suspend fun play() {
            actions += "play"
            mutableSnapshot.value =
                mutableSnapshot.value.copy(playWhenReady = true, isPlaying = true)
        }

        override suspend fun pause() {
            actions += "pause"
            mutableSnapshot.value =
                mutableSnapshot.value.copy(playWhenReady = false, isPlaying = false)
        }

        override suspend fun togglePlayPause() {
            actions += "toggle"
        }

        override suspend fun stop() {
            actions += "stop"
        }

        override suspend fun shutdown() {
            actions += "shutdown"
        }

        override suspend fun seekTo(positionMs: Long) {
            actions += "seek:$positionMs"
            progress = progress.copy(currentPositionMs = positionMs)
        }

        override suspend fun seekTo(mediaItemIndex: Int, positionMs: Long) {
            actions += "seekItem:$mediaItemIndex:$positionMs"
        }

        override suspend fun seekBack() {
            actions += "seekBack"
        }

        override suspend fun seekForward() {
            actions += "seekForward"
        }

        override suspend fun seekToNext() {
            actions += "next"
        }

        override suspend fun seekToPrevious() {
            actions += "previous"
        }

        override suspend fun seekToPreviousItem() {
            actions += "previousItem"
        }

        override suspend fun setMediaItems(
            mediaItems: List<MediaItem>,
            startIndex: Int,
            startPositionMs: Long
        ) {
            actions += "setMediaItems"
        }

        override suspend fun addMediaItems(mediaItems: List<MediaItem>) {
            actions += "addMediaItems"
        }

        override suspend fun addMediaItems(index: Int, mediaItems: List<MediaItem>) {
            actions += "addMediaItems:$index"
        }

        override suspend fun removeMediaItem(mediaItemIndex: Int) {
            actions += "remove:$mediaItemIndex"
        }

        override suspend fun moveMediaItem(fromMediaItemIndex: Int, toMediaItemIndex: Int) {
            actions += "moveMedia:$fromMediaItemIndex:$toMediaItemIndex"
        }

        override suspend fun moveMediaItemInPlayOrder(from: Int, to: Int) {
            actions += "moveOrder:$from:$to"
        }

        override suspend fun clearMediaItems() {
            actions += "clear"
        }

        override suspend fun setShuffleModeEnabled(enabled: Boolean, fromStart: Boolean) {
            actions += "shuffle:$enabled"
            mutableSnapshot.value = mutableSnapshot.value.copy(shuffleModeEnabled = enabled)
        }

        override suspend fun setRepeatMode(repeatMode: Int) {
            actions += "repeat:$repeatMode"
            mutableSnapshot.value = mutableSnapshot.value.copy(repeatMode = repeatMode)
        }

        override suspend fun setSpeed(speed: Float) {
            actions += "speed:$speed"
        }

        override suspend fun setBackend(backend: PlaybackBackend) {
            actions += "backend:$backend"
        }

        override suspend fun readProgress(): PlaybackProgress = progress
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)
    private val playback = FakePlayback()
    private val volume = FakeVolume(45)
    private val speaker = RemoteSpeaker(
        scope = scope,
        playback = playback,
        volume = volume,
        describe = { items ->
            items.map {
                HandoffSong(
                    trackId = it.mediaId,
                    mbid = null,
                    title = it.mediaMetadata.title?.toString().orEmpty(),
                    artist = it.mediaMetadata.artist?.toString(),
                    album = null,
                    durationSec = 180
                )
            }
        },
        ioDispatcher = Dispatchers.Unconfined
    )

    @After
    fun tearDown() {
        scope.cancel()
    }

    private fun item(id: String, title: String): MediaItem = MediaItem.Builder()
        .setMediaId(id)
        .setMediaMetadata(MediaMetadata.Builder().setTitle(title).setArtist("Artist").build())
        .build()

    @Test
    fun `remote-open sends state and remote-do controls playback and volume`() = runBlocking {
        val sent = mutableListOf<LinkMessage>()
        val entries = listOf(
            PlaybackQueueEntry(0, item("s1", "Song One")),
            PlaybackQueueEntry(1, item("s2", "Song Two"))
        )
        playback.setSnapshot(
            PlaybackSnapshot(
                queueInPlayOrder = entries,
                currentMediaItem = entries[0].mediaItem,
                currentMediaItemIndex = 0,
                currentPlayOrderIndex = 0,
                playbackState = Player.STATE_READY
            )
        )

        speaker.joined("PC") {
            sent += it
            true
        }
        speaker.hear("PC", LinkMessage.RemoteOpen("open-1"))
        yield()

        val initial = sent.filterIsInstance<LinkMessage.RemoteState>().last()
        assertEquals("open-1", initial.id)
        assertEquals(45, initial.volume)
        assertEquals("Song One", initial.song?.title)
        assertEquals(2, initial.total)

        speaker.hear("PC", LinkMessage.RemoteDo("d1", "volume", level = 80))
        speaker.hear("PC", LinkMessage.RemoteDo("d2", "play"))
        speaker.hear("PC", LinkMessage.RemoteDo("d3", "seek", positionMs = 30_000))
        speaker.hear("PC", LinkMessage.RemoteDo("d4", "next"))
        speaker.hear("PC", LinkMessage.RemoteDo("d5", "shuffle", on = true))
        speaker.hear("PC", LinkMessage.RemoteDo("d6", "repeat", mode = "all"))
        speaker.hear("PC", LinkMessage.RemoteDo("d7", "jump", queue = initial.queue, index = 1))
        speaker.hear("PC", LinkMessage.RemoteDo("d8", "jump", queue = "stale", index = 0))
        yield()

        assertEquals(80, volume.level)
        assertTrue(
            playback.actions.containsAll(
                listOf(
                    "play",
                    "seek:30000",
                    "next",
                    "shuffle:true",
                    "repeat:${Player.REPEAT_MODE_ALL}",
                    "seekItem:1:0"
                )
            )
        )
        val dones = sent.filterIsInstance<LinkMessage.RemoteDone>().associateBy { it.id }
        assertTrue(dones["d1"]!!.ok)
        assertTrue(dones["d2"]!!.ok)
        assertTrue(dones["d7"]!!.ok)
        assertFalse(dones["d8"]!!.ok)
        assertEquals(LinkMessage.QUEUE_CHANGED, dones["d8"]!!.reason)

        speaker.hear("PC", LinkMessage.RemoteList("l1", from = 0, count = 10))
        yield()
        val queue = sent.filterIsInstance<LinkMessage.RemoteQueue>().single()
        assertEquals(2, queue.total)
        assertEquals(listOf("Song One", "Song Two"), queue.songs.map { it.title })

        speaker.hear("PC", LinkMessage.RemoteClose("open-1"))
        speaker.left("PC")
    }

    @Test
    fun `empty queue returns nothing for transport actions`() = runBlocking {
        val sent = mutableListOf<LinkMessage>()
        speaker.joined("PC") {
            sent += it
            true
        }
        speaker.hear("PC", LinkMessage.RemoteDo("d1", "play"))
        speaker.hear("PC", LinkMessage.RemoteDo("d2", "seek", positionMs = 1000))
        speaker.hear("PC", LinkMessage.RemoteDo("d3", "unknown"))
        yield()

        val dones = sent.filterIsInstance<LinkMessage.RemoteDone>().associateBy { it.id }
        assertEquals(LinkMessage.NOTHING, dones["d1"]?.reason)
        assertEquals(LinkMessage.NOTHING, dones["d2"]?.reason)
        assertEquals(LinkMessage.ERROR, dones["d3"]?.reason)
    }
}
