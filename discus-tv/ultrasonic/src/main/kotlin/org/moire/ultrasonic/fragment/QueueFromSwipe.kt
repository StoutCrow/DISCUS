/*
 * QueueFromSwipe.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import com.google.android.material.snackbar.Snackbar
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.aboveBottomBar
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.util.toastingExceptionHandler

/** Swipe action: queue one song, then offer Undo (which takes it out of the queue again). */
internal fun Fragment.queueFromSwipe(
    track: Track,
    next: Boolean,
    playback: PlaybackRepository,
    playbackQueue: PlaybackQueueActions
) {
    val snapshot = playback.snapshot.value
    val size = snapshot.queueInPlayOrder.size
    val insertAt = if (next) (snapshot.currentMediaItemIndex + 1).coerceIn(0, size) else size
    viewLifecycleOwner.lifecycleScope.launch(toastingExceptionHandler()) {
        playbackQueue.add(
            tracks = listOf(track),
            insertionMode = if (next) {
                QueueInsertionMode.AFTER_CURRENT
            } else {
                QueueInsertionMode.APPEND
            },
            autoPlay = size == 0
        )
    }
    Snackbar.make(
        requireView(),
        if (next) R.string.swipe_playing_next else R.string.swipe_added_to_queue,
        Snackbar.LENGTH_LONG
    ).aboveBottomBar(requireActivity()).setAction(R.string.swipe_undo) {
        lifecycleScope.launch(toastingExceptionHandler()) {
            // The queue can change while the bar is up: only take out the song we added.
            val added = playback.snapshot.value.queueInPlayOrder
                .firstOrNull { it.mediaItemIndex == insertAt }
            if (added?.mediaItem?.mediaId == track.id) playback.removeMediaItem(insertAt)
        }
    }.show()
}
