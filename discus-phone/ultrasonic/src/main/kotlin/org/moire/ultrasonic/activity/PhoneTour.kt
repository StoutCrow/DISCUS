/*
 * PhoneTour.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.view.View
import android.view.ViewGroup
import androidx.activity.ComponentActivity
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.util.ReleaseLabels
import org.moire.ultrasonic.util.UiMode
import org.moire.ultrasonic.util.UiModes
import org.moire.ultrasonic.util.toTrack
import org.moire.ultrasonic.view.TourLayer
import org.moire.ultrasonic.view.TourPart
import org.moire.ultrasonic.view.TourStep

/** What the feature tour points at on the phone: Home's own controls, then the player's. */
class PhoneTour(
    private val activity: ComponentActivity,
    private val playback: PlaybackRepository,
    private val page: () -> Int
) {
    private val root: View = activity.window.decorView
    private val offer = Runnable {
        if (!activity.hasWindowFocus()) return@Runnable // a dialog first; its end looks again
        when (page()) {
            R.id.mainFragment -> TourLayer.offer(activity, TourPart.HOME, home)

            R.id.playerFragment -> if (playing() != null) {
                TourLayer.offer(activity, TourPart.PLAYER, player)
            }
        }
    }

    private val home = listOf(
        TourStep(R.string.tour_collection, R.string.tour_collection_text) {
            find(R.id.bottom_nav)?.findViewById(R.id.collectionFragment)
        },
        TourStep(R.string.tour_settings, R.string.tour_settings_text) {
            find(R.id.action_settings)
        },
        TourStep(R.string.tour_play, R.string.tour_play_text) {
            find(R.id.now_playing_fragment)?.takeIf { it.isShown } ?: find(R.id.home_shuffle)
        }
    )

    private val player = listOf(
        TourStep(R.string.tour_visualizer, R.string.tour_visualizer_text) {
            find(R.id.button_more)?.takeIf { UiModes.current == UiMode.COMPLEX }
        },
        TourStep(R.string.tour_lyrics, R.string.tour_lyrics_text) { find(R.id.button_lyrics) },
        TourStep(R.string.tour_analog, R.string.tour_analog_text) { find(R.id.button_analog) },
        TourStep(R.string.tour_labels, R.string.tour_labels_text) {
            find(R.id.current_playing_album)?.takeIf {
                playing()?.let { ReleaseLabels.text(ReleaseLabels.of(it)) }.isNullOrEmpty().not()
            }
        }
    )

    /** Once the page that opened has come to rest. */
    fun look() {
        root.removeCallbacks(offer)
        root.postDelayed(offer, REST_MS)
    }

    private fun find(id: Int): View? =
        activity.findViewById<ViewGroup>(android.R.id.content).findViewById(id)

    private fun playing() = playback.snapshot.value.currentMediaItem?.toTrack()

    private companion object {
        const val REST_MS = 800L
    }
}
