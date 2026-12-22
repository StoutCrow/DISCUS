/*
 * DiscSpin.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.os.SystemClock
import android.view.View
import kotlin.math.abs
import kotlin.math.exp

/**
 * Turns the record in [front] while music plays, and with the finger that seeks through the song.
 * It stops where it is and goes on from there. It moves on every frame: fewer steps look choppy.
 * Instead, it only turns while it is seen.
 */
class DiscSpin(private val front: () -> View?) {
    /** All of these have to hold: playing, on screen, allowed by the battery and settings. */
    var playing = false
        set(value) = change(field != value) { field = value }
    var visible = false
        set(value) = change(field != value) { field = value }
    var allowed = false
        set(value) = change(field != value) { field = value }

    /** Something lies over the record. */
    var covered = false
        set(value) = change(field != value) { field = value }

    /** A finger has the record: it turns only as far as [turnBy] says. */
    var held = false
        set(value) = change(field != value) { field = value }

    private var disc: View? = null
    private var last = 0L

    /** What is left of the turns asked for, in degrees. */
    private var owed = 0f
    private val step = Runnable(::turn)

    private inline fun change(different: Boolean, set: () -> Unit) {
        set()
        if (different) update()
    }

    private val moves get() = (playing && !held) || owed != 0f

    /** Also to be called when another record comes to the front. */
    fun update() {
        val next = front().takeIf { moves && visible && allowed && !covered }
        if (next === disc) return
        stop()
        disc = next
        last = SystemClock.uptimeMillis()
        next?.postOnAnimation(step)
    }

    /** Turns forwards or, below zero, backwards; it glides there, paused or not. */
    fun turnBy(degrees: Float) {
        if (!visible || !allowed || covered) return
        owed += degrees
        // Not update(): that forgets what is owed when it starts on a record.
        if (disc == null) {
            disc = front() ?: return
            last = SystemClock.uptimeMillis()
            disc?.postOnAnimation(step)
        }
    }

    private fun turn() {
        val record = disc ?: return
        val now = SystemClock.uptimeMillis()
        val passed = now - last
        last = now
        val glide = if (abs(owed) < CLOSE) owed else owed * (1 - exp(-passed / GLIDE_MS))
        owed -= glide
        val played = if (playing && !held) FULL_TURN * passed / TURN_MS else 0f
        record.rotation = (record.rotation + glide + played) % FULL_TURN
        if (moves) record.postOnAnimation(step) else stop()
    }

    fun stop() {
        disc?.removeCallbacks(step)
        disc = null
        owed = 0f
    }

    companion object {
        private const val FULL_TURN = 360f
        private const val TURN_MS = 20_000L
        private const val GLIDE_MS = 70f
        private const val CLOSE = 0.3f
        private const val TURNS_PER_SONG = 4

        /** One step of a held skip button. */
        const val SKIP_TURN = 90f

        /** The turn for moving [moved] ms through a song: as it plays, but never a blur. */
        fun degrees(moved: Long, duration: Long): Float {
            val turns = moved.toFloat() / TURN_MS
            val most = TURNS_PER_SONG * moved.toFloat() / duration.coerceAtLeast(1)
            return FULL_TURN * if (abs(turns) < abs(most)) turns else most
        }
    }
}
