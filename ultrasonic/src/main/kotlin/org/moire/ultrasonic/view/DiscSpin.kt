/*
 * DiscSpin.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.os.SystemClock
import android.view.View

/**
 * Turns the record in [front] while music plays. It stops where it is and goes on from there.
 * It moves on every frame: fewer steps look choppy. Instead, it only turns while it is seen.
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

    private var disc: View? = null
    private var last = 0L
    private val step = Runnable(::turn)

    private inline fun change(different: Boolean, set: () -> Unit) {
        set()
        if (different) update()
    }

    /** Also to be called when another record comes to the front. */
    fun update() {
        val next = front().takeIf { playing && visible && allowed && !covered }
        if (next === disc) return
        stop()
        disc = next
        last = SystemClock.uptimeMillis()
        next?.postOnAnimation(step)
    }

    private fun turn() {
        val record = disc ?: return
        val now = SystemClock.uptimeMillis()
        record.rotation = (record.rotation + FULL_TURN * (now - last) / TURN_MS) % FULL_TURN
        last = now
        record.postOnAnimation(step)
    }

    fun stop() {
        disc?.removeCallbacks(step)
        disc = null
    }

    private companion object {
        const val FULL_TURN = 360f
        const val TURN_MS = 20_000L
    }
}
