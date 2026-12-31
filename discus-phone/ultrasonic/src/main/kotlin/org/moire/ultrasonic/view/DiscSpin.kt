/*
 * DiscSpin.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.os.SystemClock
import android.view.View
import kotlin.math.IEEErem
import kotlin.math.abs
import kotlin.math.exp

/**
 * Turns the record in [front] in step with the song: the same moment always has the same angle,
 * so it stops, seeks and speeds up with it. It moves on every frame: fewer steps look choppy.
 * Instead, it only turns while it is seen. One turn takes [turnMs] of the song; below zero, it
 * goes the other way.
 */
class DiscSpin(
    private val turnMs: Long = TURN_MS,
    private val spinDownMs: Long = 0L,
    private val spinUpMs: Long = if (spinDownMs > 0L) DEFAULT_SPIN_UP_MS else 0L,
    private val front: () -> View?
) {
    /** All of these have to hold: playing, on screen, allowed by the battery and settings. */
    var playing = false
        set(value) = change(field != value) {
            val now = SystemClock.uptimeMillis()
            place = placeAt(now)
            if (!field && value && !held && spinUpMs > 0L) {
                spinUpStartMs = now
            }
            if (field && !value && !held && spinDownMs > 0L) {
                place += spinDownMs * speed
            }
            placedAt = now
            field = value
        }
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

    /** Where the song was at [placedAt]; it goes on from there at [speed]. */
    private var place = 0f
    private var placedAt = 0L
    private var spinUpStartMs = 0L
    private var speed = 1f
    var onStep: ((Float) -> Unit)? = null

    private inline fun change(different: Boolean, set: () -> Unit) {
        set()
        if (different) update()
    }

    private fun placeAt(now: Long) = if (playing) place + (now - placedAt) * speed else place

    /** How far [record] still is from the angle of the song's place. */
    private fun off(record: View, now: Long = SystemClock.uptimeMillis()) =
        shortest(turnOf(placeAt(now), turnMs) - record.rotation)

    private fun moves(record: View) = owed != 0f || (!held && (playing || abs(off(record)) > CLOSE))

    /** Also to be called when another record comes to the front. */
    fun update() {
        val next = front()?.takeIf { visible && allowed && !covered && moves(it) }
        if (next === disc) return
        stop()
        disc = next
        last = SystemClock.uptimeMillis()
        next?.postOnAnimation(step)
    }

    /** The song is [positionMs] in and plays at [speed]. Between two calls it goes on by itself. */
    fun at(positionMs: Long, speed: Float = 1f) {
        place = positionMs.toFloat()
        placedAt = SystemClock.uptimeMillis()
        this.speed = speed
        if (disc == null) update()
    }

    /** The song jumps by [ms]: the record goes there the same way round. */
    fun skip(ms: Long) {
        at((placeAt(SystemClock.uptimeMillis()).toLong() + ms).coerceAtLeast(0), speed)
        turnBy(turnOf(ms.toFloat(), turnMs))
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
        val glide = when {
            !playing && spinDownMs > 0L -> SPIN_DOWN_GLIDE_MS

            playing && spinUpMs > 0L -> {
                val t = ((now - spinUpStartMs) / spinUpMs.toFloat()).coerceIn(0f, 1f)
                val smooth = t * t * (3f - 2f * t)
                SPIN_UP_GLIDE_MS - (SPIN_UP_GLIDE_MS - GLIDE_MS) * smooth
            }

            else -> GLIDE_MS
        }
        val part = 1 - exp(-passed / glide)
        // First the turns asked for, then the rest of the way to the song's own angle.
        val asked = if (abs(owed) < CLOSE) owed else owed * part
        owed -= asked
        record.rotation += asked
        val rest = if (held || owed != 0f) 0f else off(record, now) * part
        record.rotation = (record.rotation + rest) % FULL_TURN
        onStep?.invoke(record.rotation)
        if (moves(record)) record.postOnAnimation(step) else stop()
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
        private const val SPIN_DOWN_GLIDE_MS = 180f
        private const val SPIN_UP_GLIDE_MS = 280f
        private const val DEFAULT_SPIN_UP_MS = 480L
        private const val CLOSE = 0.3f
        private const val TURNS_PER_SONG = 4

        /** The angle of a place in a song. */
        fun turnOf(positionMs: Float, turnMs: Long = TURN_MS): Float =
            FULL_TURN * positionMs / turnMs

        /** The same turn the short way round: at most half of one, either way. */
        fun shortest(degrees: Float): Float = degrees.IEEErem(FULL_TURN)

        /** The turn for moving [moved] ms through a song: as it plays, but never a blur. */
        fun degrees(moved: Long, duration: Long): Float {
            val turns = moved.toFloat() / TURN_MS
            val most = TURNS_PER_SONG * moved.toFloat() / duration.coerceAtLeast(1)
            return FULL_TURN * if (abs(turns) < abs(most)) turns else most
        }
    }
}
