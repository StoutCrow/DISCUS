/*
 * TurningLogo.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.view.View
import android.widget.ImageView
import androidx.activity.ComponentActivity
import androidx.appcompat.widget.Toolbar
import androidx.core.view.isVisible
import androidx.core.widget.ImageViewCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.util.IconColour
import org.moire.ultrasonic.util.RichMotion

/** The logo above the Library: its record turns in step with the song, where motion is allowed. */
class TurningLogo(
    private val activity: ComponentActivity,
    private val playback: PlaybackRepository
) {
    private val logo: View = activity.findViewById(R.id.logo)
    private val record: ImageView = activity.findViewById(R.id.logo_record)
    private val spin = DiscSpin { record }
    private val shown = MutableStateFlow(false)
    private val toolbar: Toolbar = activity.findViewById(R.id.toolbar)
    private val titleStart = toolbar.contentInsetStart

    init {
        activity.lifecycleScope.launch {
            activity.repeatOnLifecycle(Lifecycle.State.STARTED) {
                try {
                    launch { RichMotion.light.collect { spin.allowed = it } }
                    follow()
                } finally {
                    spin.visible = false
                }
            }
        }
    }

    fun show(on: Boolean) {
        logo.isVisible = on
        // Each time, as the settings may have changed it.
        val colour = activity.getColorStateList(IconColour.chosen.colour)
        ImageViewCompat.setImageTintList(record, colour)
        // The title moves over for it.
        val room = if (on) (ROOM_DP * activity.resources.displayMetrics.density).toInt() else 0
        toolbar.setContentInsetsRelative(titleStart + room, toolbar.contentInsetEnd)
        shown.value = on
    }

    private suspend fun follow() {
        val song = playback.snapshot
            .map { Triple(it.isPlaying, it.speed, it.currentMediaItem?.mediaId) }
        combine(shown, song, ::Pair).distinctUntilChanged().collectLatest { (on, now) ->
            val (playing, speed) = now
            spin.visible = on
            spin.playing = playing
            while (on) {
                spin.at(playback.readProgress().currentPositionMs, speed)
                if (!playing) break
                delay(CHECK_MS)
            }
        }
    }

    private companion object {
        const val ROOM_DP = 42

        /** Someone may seek from the notification. */
        const val CHECK_MS = 1_000L
    }
}
