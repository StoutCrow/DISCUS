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
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.aboveBottomBar
import org.moire.ultrasonic.service.PhoneQueue
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueReplacer
import org.moire.ultrasonic.service.ServerQueue
import org.moire.ultrasonic.service.SharedQueue
import org.moire.ultrasonic.service.toSong
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.view.FeatureTour
import org.moire.ultrasonic.view.TourLayer
import org.moire.ultrasonic.view.TourPart

/** Offers to go on with what another device played, when the app opens and nothing plays. */
class QueueOffer(
    private val activity: ComponentActivity,
    private val shared: SharedQueue,
    private val playback: PlaybackRepository,
    private val replacer: QueueReplacer
) {
    private var bar: Snackbar? = null

    fun start(root: View) = activity.lifecycleScope.launch {
        activity.repeatOnLifecycle(Lifecycle.State.STARTED) {
            launch { look() }
            // Playing something else here is an answer too; the bar covers the play button.
            launch { playback.snapshot.collect { if (it.isPlaying) bar?.dismiss() } }
            shared.offer.collect { queue ->
                // It would lie over the tour's card, so it waits for the tour to be over.
                while (queue != null && (FeatureTour.due() == TourPart.HOME || TourLayer.isUp(activity))) {
                    delay(TOUR_CHECK_MS)
                }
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
        val text = activity.getString(R.string.queue_offer, deviceOf(queue), song)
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

    private fun deviceOf(queue: ServerQueue) = if (queue.changedBy == DESKTOP) {
        activity.getString(R.string.queue_your_pc)
    } else {
        queue.changedBy
    }

    private fun takeOver(queue: ServerQueue) {
        shared.answer(queue)
        val start = QueueReplacer.Start(queue.tracks, queue.index, queue.positionMs, play = true)
        activity.lifecycleScope.launch { replacer.replace(start, deviceOf(queue)) }
    }

    private companion object {
        /** The name Discus Desktop gives to the server. */
        const val DESKTOP = "DiscusDesktop"
        const val MAX_LINES = 3
        const val TOUR_CHECK_MS = 500L
    }
}
