/*
 * SwipeStar.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.adapters

import androidx.fragment.app.Fragment
import androidx.media3.common.HeartRating
import com.google.android.material.snackbar.Snackbar
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.UltrasonicBus

/** Stars or unstars a swiped song, with Undo. [redraw] shows the new star after an Undo. */
fun Fragment.starFromSwipe(track: Track, redraw: () -> Unit) {
    fun set(starred: Boolean) {
        track.starred = starred
        UltrasonicBus.publishRatingSubmitted(
            RatingUpdate(track.id, HeartRating(starred), track = track)
        )
    }
    set(!track.starred)
    val message = if (track.starred) R.string.swipe_starred else R.string.swipe_unstarred
    Snackbar.make(requireView(), message, Snackbar.LENGTH_LONG)
        .aboveBottomBar(requireActivity())
        .setAction(R.string.swipe_undo) {
            set(!track.starred)
            redraw()
        }
        .show()
}
