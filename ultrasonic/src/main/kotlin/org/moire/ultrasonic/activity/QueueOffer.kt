/*
 * QueueOffer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.view.View
import androidx.activity.ComponentActivity
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.google.android.material.snackbar.Snackbar
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.aboveBottomBar
import org.moire.ultrasonic.service.PhoneQueue
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.ServerQueue
import org.moire.ultrasonic.service.SharedQueue
import org.moire.ultrasonic.service.toSong
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.toMediaItem

/** Offers to go on with what another device played, when the app opens and nothing plays. */
class QueueOffer(
    private val activity: ComponentActivity,
    private val shared: SharedQueue,
    private val playback: PlaybackRepository
) {
    private var bar: Snackbar? = null

    fun start(root: View) = activity.lifecycleScope.launch {
        activity.repeatOnLifecycle(Lifecycle.State.STARTED) {
            launch { look() }
            shared.offer.collect { queue ->
                val old = bar
                bar = null
                old?.dismiss()
                bar = queue?.let { show(root, it) }
            }
        }
    }

    private suspend fun look() {
        val position = playback.readProgress().currentPositionMs
        val now = playback.snapshot.value
        if (now.isPlaying) return
        shared.look(PhoneQueue(listOfNotNull(now.currentMediaItem?.toSong()), 0, position))
    }

    private fun show(root: View, queue: ServerQueue): Snackbar {
        val track = queue.tracks[queue.index]
        val song = SongText.line(track.title, SongText.artists(track.artist))
        val device = if (queue.changedBy == DESKTOP) {
            activity.getString(R.string.queue_your_pc)
        } else {
            queue.changedBy
        }
        val text = activity.getString(R.string.queue_offer, device, song)
        return Snackbar.make(root, text, Snackbar.LENGTH_INDEFINITE)
            .setTextMaxLines(MAX_LINES)
            .setAction(R.string.queue_continue) { takeOver(queue) }
            .setCloseIconVisible(true)
            .addCallback(object : Snackbar.Callback() {
                override fun onDismissed(closed: Snackbar?, event: Int) {
                    // Another message only pushed it away; then it comes back next time.
                    val refused = closed === bar && event != DISMISS_EVENT_CONSECUTIVE
                    if (refused) shared.answer(queue)
                }
            })
            .aboveBottomBar(activity)
            .apply { show() }
    }

    private fun takeOver(queue: ServerQueue) {
        shared.answer(queue)
        activity.lifecycleScope.launch {
            // It comes in the order it played there.
            playback.setShuffleModeEnabled(false)
            playback.setMediaItems(
                queue.tracks.map { it.toMediaItem() },
                queue.index,
                queue.positionMs
            )
            playback.prepare()
            playback.play()
        }
    }

    private companion object {
        /** The name Discus Desktop gives to the server. */
        const val DESKTOP = "DiscusDesktop"
        const val MAX_LINES = 3
    }
}
