/*
 * DiscSpin.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.os.SystemClock
import android.view.View
import org.moire.ultrasonic.util.RichMotion

/**
 * Turns the record in [front] while music plays. It stops where it is and goes on from there.
 * It moves in steps, larger ones on a weak phone: each step has the whole player drawn again.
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

    private val stepMs = if (RichMotion.weakPhone) WEAK_STEP_MS else STEP_MS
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
        next?.postOnAnimationDelayed(step, stepMs)
    }

    private fun turn() {
        val record = disc ?: return
        val now = SystemClock.uptimeMillis()
        record.rotation = (record.rotation + FULL_TURN * (now - last) / TURN_MS) % FULL_TURN
        last = now
        record.postOnAnimationDelayed(step, stepMs)
    }

    fun stop() {
        disc?.removeCallbacks(step)
        disc = null
    }

    private companion object {
        const val FULL_TURN = 360f
        const val TURN_MS = 20_000L
        const val STEP_MS = 24L
        const val WEAK_STEP_MS = 50L
    }
}
