/*
 * TvTour.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.View
import android.view.ViewGroup
import androidx.core.view.children
import org.moire.ultrasonic.R
import org.moire.ultrasonic.view.TourStep

/** What the feature tour points at on a television: the side menu and Home, then the player. */
object TvTour {
    const val REST_MS = 800L

    fun home(tv: TvActivity) = listOf(
        TourStep(R.string.tour_collection, R.string.tour_collection_text) {
            tv.findViewById(R.id.tv_rail_library)
        },
        TourStep(R.string.tour_settings, R.string.tour_settings_text) {
            tv.findViewById(R.id.tv_rail_settings)
        },
        TourStep(R.string.tour_play, R.string.tour_play_text) { top(tv, R.id.tv_shuffle_all) }
    )

    fun player(tv: TvActivity) = listOf(
        TourStep(R.string.tour_visualizer, R.string.tour_visualizer_text) {
            top(tv, R.id.tv_visualizer)
        },
        TourStep(R.string.tour_lyrics, R.string.tour_lyrics_text) { top(tv, R.id.tv_lyrics) },
        TourStep(R.string.tour_analog, R.string.tour_analog_text) { top(tv, R.id.tv_analog) },
        TourStep(R.string.tour_labels, R.string.tour_labels_text) {
            top(tv, R.id.tv_edition_badge)
        }
    )

    /** In the screen on top: the ones under it keep their views. */
    private fun top(tv: TvActivity, id: Int): View? =
        tv.findViewById<ViewGroup>(R.id.tv_content).children.lastOrNull()?.findViewById(id)
}
