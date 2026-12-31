/*
 * QueueReplacer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.MediaItem
import androidx.media3.common.Player
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.toMediaItem

/** Puts the queue of another device in place of this phone's, which can be brought back. */
class QueueReplacer(private val playback: PlaybackRepository) {
    /** A queue in the order it plays. */
    data class Start(
        val tracks: List<Track>,
        val index: Int,
        val positionMs: Long,
        val play: Boolean,
        @Player.RepeatMode val repeat: Int? = null
    )

    /** What was here before. [from] is the device whose queue took its place. */
    class Before internal constructor(
        val from: String,
        internal val items: List<MediaItem>,
        internal val index: Int,
        internal val positionMs: Long,
        internal val played: Boolean,
        internal val repeat: Int
    )

    private val mutableBefore = MutableStateFlow<Before?>(null)

    /** For as long as Undo is offered. */
    val before: StateFlow<Before?> = mutableBefore

    suspend fun replace(start: Start, from: String) {
        val items = withContext(Dispatchers.Default) { start.tracks.map { it.toMediaItem() } }
        val old = now(from)
        put(items, start.index, start.positionMs, start.play, start.repeat)
        // An empty queue is nothing to go back to.
        mutableBefore.value = old.takeIf { it.items.isNotEmpty() }
    }

    suspend fun undo(paused: Boolean = false) {
        val old = mutableBefore.value ?: return
        forget(old)
        put(old.items, old.index, old.positionMs, old.played && !paused, old.repeat)
    }

    fun forget(old: Before) {
        mutableBefore.compareAndSet(old, null)
    }

    private suspend fun now(from: String): Before {
        val now = playback.snapshot.value
        return Before(
            from,
            now.queueInPlayOrder.map { it.mediaItem },
            now.currentPlayOrderIndex.coerceAtLeast(0),
            playback.readProgress().currentPositionMs,
            now.playWhenReady,
            now.repeatMode
        )
    }

    private suspend fun put(
        items: List<MediaItem>,
        index: Int,
        positionMs: Long,
        play: Boolean,
        repeat: Int?
    ) {
        // The list is in the order it plays already.
        playback.setShuffleModeEnabled(false)
        repeat?.let { playback.setRepeatMode(it) }
        if (!play) playback.pause()
        playback.setMediaItems(items, index, positionMs)
        playback.prepare()
        if (play) playback.play()
    }
}
