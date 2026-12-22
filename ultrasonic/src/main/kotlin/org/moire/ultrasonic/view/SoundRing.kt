/*
 * SoundRing.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.os.SystemClock
import android.util.AttributeSet
import android.view.View
import kotlin.math.min
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.SoundLevels
import org.moire.ultrasonic.util.RichMotion

/**
 * The visualizer: it moves around the record with the music, deep sounds at the bottom and high
 * ones at the top, the same on both sides. It lies behind the covers and is as large. What it
 * looks like is a [RingStyle].
 */
class SoundRing(context: Context, attrs: AttributeSet?) : View(context, attrs) {
    /** All of these have to hold: playing, on screen, allowed by the battery and settings. */
    var playing = false
        set(value) = change { field = value }
    var visible = false
        set(value) = change { field = value }
    var allowed = false
        set(value) = change { field = value }

    /** Something lies over the record. */
    var covered = false
        set(value) = change { field = value }

    /** No finger moves the covers. */
    var settled = true
        set(value) = change { field = value }

    var colour = 0
        set(value) {
            field = value
            paint.color = value
            invalidate()
        }

    /** The height above and below this view that it may draw over. */
    var spare = 0

    /** The height it needs above and below the covers. */
    val leastRoom get() = (LEAST_DP * density).toInt()

    private val density = resources.displayMetrics.density
    private val margin = resources.getDimensionPixelSize(R.dimen.player_cover_margin)

    // Square ends: round ones cost a weak phone almost twice as much.
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { strokeCap = Paint.Cap.BUTT }
    private val shown = FloatArray(SoundLevels.BANDS)
    private val frame = RingFrame(shown)
    private var art = RingStyle.BARS.create(density)
    private var strength = 0f
    private var last = 0L

    fun setStyle(style: RingStyle) {
        art = style.create(density)
        invalidate()
    }
    private val runs get() = playing && visible && allowed && !covered && settled

    private inline fun change(set: () -> Unit) {
        val before = runs
        set()
        SoundLevels.wanted = playing && visible && allowed && !covered
        if (runs != before) invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val now = SystemClock.uptimeMillis()
        // After a rest there is no time to catch up with.
        val passed = min(now - last, LONGEST_MS)
        last = now
        strength += ((if (runs) 1f else 0f) - strength) * part(passed, FADE_MS)
        if (!runs && strength < GONE) {
            strength = 0f
            shown.fill(0f)
            return
        }
        ease(passed)
        place()
        paint.alpha = (ALPHA * strength).toInt()
        frame.passed = passed
        art.draw(canvas, frame, paint)
        // Half as often on a weak phone: the record needs its time to turn smoothly.
        if (RichMotion.weakPhone) {
            postInvalidateDelayed(WEAK_STEP_MS)
        } else {
            postInvalidateOnAnimation()
        }
    }

    private fun ease(passed: Long) {
        val levels = SoundLevels.now()
        for (i in shown.indices) {
            val target = levels?.get(i) ?: 0f
            shown[i] +=
                (target - shown[i]) * part(passed, if (target > shown[i]) UP_MS else DOWN_MS)
        }
    }

    private fun place() {
        val record = min(width - 2 * margin, height) / 2f * RoundedCoverView.DISC
        frame.x = width / 2f
        frame.y = height / 2f
        frame.from = record + GAP_DP * density
        val free = min(frame.x, frame.y + spare) - frame.from - EDGE_DP * density
        frame.room = free.coerceIn(0f, LONGEST_DP * density)
        frame.strength = strength
    }
    override fun onDetachedFromWindow() {
        SoundLevels.wanted = false
        super.onDetachedFromWindow()
    }

    private companion object {
        const val GAP_DP = 6
        const val EDGE_DP = 4
        const val LEAST_DP = 20
        const val LONGEST_DP = 30
        const val ALPHA = 210
        const val UP_MS = 35f
        const val DOWN_MS = 130f
        const val FADE_MS = 150f
        const val LONGEST_MS = 100L
        const val GONE = 0.02f
        const val WEAK_STEP_MS = 33L
    }
}
