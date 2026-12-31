/*
 * PlayingBars.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.content.res.ColorStateList
import android.graphics.Canvas
import android.graphics.ColorFilter
import android.graphics.Paint
import android.graphics.PixelFormat
import android.graphics.drawable.Drawable
import android.os.SystemClock
import kotlin.math.abs
import kotlin.math.sin
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import org.moire.ultrasonic.util.RichMotion

/** Three small bars on the row of the playing song; they move while [moves] is on. */
class PlayingBars(private val size: Int, colour: Int) : Drawable() {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = colour }
    private val plain = colour
    private val step = Runnable {
        invalidateSelf()
        next()
    }

    var moves = false
        set(value) {
            if (field == value) return
            field = value
            next()
            invalidateSelf()
        }

    /** Moves while the song is [playing] and the battery and settings allow it. */
    fun follow(scope: CoroutineScope, playing: Boolean): Job? {
        if (!playing) {
            moves = false
            return null
        }
        return scope.launch(Dispatchers.Main) { RichMotion.light.collect { moves = it } }
    }

    // Ten steps a second are enough for bars this small.
    private fun next() {
        unscheduleSelf(step)
        if (moves && isVisible) scheduleSelf(step, SystemClock.uptimeMillis() + STEP_MS)
    }

    override fun setVisible(visible: Boolean, restart: Boolean): Boolean {
        val changed = super.setVisible(visible, restart)
        if (changed) next()
        return changed
    }

    override fun draw(canvas: Canvas) {
        val room = bounds.height() * TALLEST
        val bottom = bounds.exactCenterY() + room / 2
        val slot = bounds.width() * TALLEST / BARS
        val left = bounds.exactCenterX() - slot * BARS / 2
        val time = if (moves) SystemClock.uptimeMillis() / BEAT_MS else 0f
        repeat(BARS) { i ->
            val part = LOWEST + (1 - LOWEST) * abs(sin(time * SPEEDS[i] + i + 1f))
            val x = left + slot * i
            canvas.drawRect(x, bottom - room * part, x + slot * WIDE, bottom, paint)
        }
    }

    override fun getIntrinsicWidth() = size

    override fun getIntrinsicHeight() = size

    override fun setTintList(tint: ColorStateList?) {
        paint.color = tint?.defaultColor ?: plain
        invalidateSelf()
    }

    override fun setAlpha(alpha: Int) = Unit

    override fun setColorFilter(colorFilter: ColorFilter?) = Unit

    @Deprecated("Deprecated in Java")
    override fun getOpacity(): Int = PixelFormat.TRANSLUCENT

    private companion object {
        const val BARS = 3
        const val STEP_MS = 100L
        const val BEAT_MS = 260f
        const val TALLEST = 0.7f
        const val LOWEST = 0.25f
        const val WIDE = 0.68f
        val SPEEDS = floatArrayOf(1f, 1.37f, 0.81f)
    }
}
