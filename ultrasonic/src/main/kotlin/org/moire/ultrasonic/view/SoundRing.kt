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
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.min
import kotlin.math.sin
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.SoundLevels
import org.moire.ultrasonic.util.RichMotion

/**
 * The visualizer: bars around the record that follow the music, deep sounds at the bottom and
 * high ones at the top, the same on both sides. It lies behind the covers and is as large.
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

    private val density = resources.displayMetrics.density
    private val margin = resources.getDimensionPixelSize(R.dimen.player_cover_margin)
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        // Square ends: round ones cost a weak phone almost twice as much.
        strokeCap = Paint.Cap.BUTT
        strokeWidth = BAR_DP * density
    }
    private val bars = 2 * SoundLevels.BANDS
    private val across = FloatArray(bars) { sin(angle(it)).toFloat() }
    private val down = FloatArray(bars) { cos(angle(it)).toFloat() }
    private val shown = FloatArray(SoundLevels.BANDS)
    private val lines = FloatArray(bars * POINTS)
    private var strength = 0f
    private var last = 0L

    /** From the bottom, half of the bars go up on the right and half on the left. */
    private fun angle(bar: Int): Double {
        val step = PI / SoundLevels.BANDS * (bar % SoundLevels.BANDS + HALF_STEP)
        return if (bar < SoundLevels.BANDS) step else -step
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
        canvas.drawLines(lines, paint)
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
        val from = record + GAP_DP * density
        val rest = REST_DP * density
        val room = min(LONGEST_DP * density, width / 2f - from - 2 * rest)
        for (bar in 0 until bars) {
            val to = from + rest + room * strength * shown[bar % SoundLevels.BANDS]
            val at = bar * POINTS
            lines[at] = width / 2f + across[bar] * from
            lines[at + 1] = height / 2f + down[bar] * from
            lines[at + 2] = width / 2f + across[bar] * to
            lines[at + LAST_POINT] = height / 2f + down[bar] * to
        }
    }

    /** How much of the way is done after [passed] ms when it takes about [time]. */
    private fun part(passed: Long, time: Float) = 1 - exp(-passed / time)

    override fun onDetachedFromWindow() {
        SoundLevels.wanted = false
        super.onDetachedFromWindow()
    }

    private companion object {
        const val POINTS = 4
        const val LAST_POINT = 3
        const val HALF_STEP = 0.5
        const val BAR_DP = 3
        const val GAP_DP = 6
        const val REST_DP = 2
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
