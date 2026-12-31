/*
 * QueueSharer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.MediaItem
import androidx.media3.common.Player
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * Decides when the queue goes to the server: shortly after a change and once a minute while
 * playing, but not before something played. A queue that is only restored when the app starts
 * would replace what another device left meanwhile. Main thread only.
 *
 * [player] is null when the queue is not this phone's to share.
 */
internal class QueueSharer(
    private val scope: CoroutineScope,
    private val player: () -> Player?,
    private val save: (PhoneQueue) -> Unit
) {
    private var started = false
    private var job: Job? = null

    fun onChanged() {
        if (player()?.isPlaying == true) started = true
        if (!started) return
        job?.cancel()
        job = scope.launch(Dispatchers.Main) {
            delay(SETTLE_MS)
            send()
            while (player()?.isPlaying == true) {
                delay(REPEAT_MS)
                send()
            }
        }
    }

    /** The last chance, unless the pause before it was already sent. */
    fun close() {
        if (job?.isActive == true) send()
        job?.cancel()
    }

    private fun send() {
        player()?.takeIf { it.mediaItemCount > 0 }?.let { save(it.phoneQueue()) }
    }

    companion object {
        const val SETTLE_MS = 1_000L

        /** Each time wakes the radio, so not more often than a minute. */
        const val REPEAT_MS = 60_000L
    }
}

/** The queue in the order it plays, which with shuffle is not the order of the player's list. */
private fun Player.phoneQueue(): PhoneQueue {
    val timeline = currentTimeline
    val order = ArrayList<Int>(mediaItemCount)
    var next = timeline.getFirstWindowIndex(shuffleModeEnabled)
    while (next in 0 until mediaItemCount && order.size < mediaItemCount) {
        order += next
        next = timeline.getNextWindowIndex(next, Player.REPEAT_MODE_OFF, shuffleModeEnabled)
    }
    return PhoneQueue(
        order.map { getMediaItemAt(it).toSong() },
        order.indexOf(currentMediaItemIndex).coerceAtLeast(0),
        currentPosition
    )
}

fun MediaItem.toSong() = PhoneQueue.Song(
    mediaId,
    mediaMetadata.extras?.getInt("serverId") ?: 0,
    mediaMetadata.extras?.getString("path")
)
