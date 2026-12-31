/*
 * PracticePlayer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.os.Looper
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.PlayerMessage

/** Does with the player what [Practice] asks for. For the main thread. */
class PracticePlayer(private val player: () -> Player, private val onChanged: () -> Unit) {
    private var before: Practice.State = Practice.State()
    private var speedBefore = 1f
    private var end: PlayerMessage? = null

    fun apply(state: Practice.State) {
        val old = before
        before = state
        val now = player()
        if (state.on && !old.on) speedBefore = now.playbackParameters.speed
        if (state.on != old.on || state.key != old.key) {
            val speed = if (state.on) now.playbackParameters.speed else speedBefore
            if (state.on || old.on) {
                now.playbackParameters = PlaybackParameters(speed, Practice.pitch)
            }
            onChanged()
        }
        if (state.part != old.part) repeat(state.part)
    }

    private fun repeat(part: Practice.Part?) {
        end?.cancel()
        end = null
        val exo = player() as? ExoPlayer ?: return
        if (part == null) return
        end = exo.createMessage { _, _ -> if (end != null) exo.seekTo(part.fromMs) }
            .setLooper(Looper.getMainLooper())
            .setPosition(part.toMs)
            .setDeleteAfterDelivery(false)
            .send()
        exo.seekTo(part.fromMs)
    }
}
