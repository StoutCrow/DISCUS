/*
 * WaveformDrawable.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.content.res.ColorStateList
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ColorFilter
import android.graphics.Paint
import android.graphics.PixelFormat
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.Drawable
import android.graphics.drawable.LayerDrawable

/**
 * How loud a song is over time ([peaks], 0 to 1), as thin bars; those already played are bright.
 * It is taller than the plain bar and draws beyond its bounds, around the same middle.
 */
class WaveformDrawable(
    private val peaks: FloatArray,
    private val height: Float,
    private val rest: Int,
    private val density: Float
) : Drawable() {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeCap = Paint.Cap.ROUND
        strokeWidth = BAR_DP * density
    }
    private val step = STEP_DP * density
    private var played = Color.WHITE

    override fun draw(canvas: Canvas) {
        val bars = (bounds.width() / step).toInt()
        if (bars <= 0 || peaks.isEmpty()) return
        val edge = bounds.left + bounds.width() * level / MAX_LEVEL
        val middle = bounds.exactCenterY()
        repeat(bars) { i ->
            val x = bounds.left + step * (i + HALF)
            val peak = peaks[(i * peaks.size / bars).coerceAtMost(peaks.lastIndex)]
            val half = (peak.coerceAtLeast(QUIETEST) * height - paint.strokeWidth) / 2
            paint.color = if (x <= edge) played else rest
            canvas.drawLine(x, middle - half, x, middle + half, paint)
        }
    }

    override fun onLevelChange(level: Int): Boolean {
        invalidateSelf()
        return true
    }

    /** The progress bar's tint is the colour of the played part. */
    override fun setTintList(tint: ColorStateList?) {
        played = tint?.defaultColor ?: Color.WHITE
        invalidateSelf()
    }

    // The progress bar copies its layers before it tints them.
    override fun getConstantState() = object : ConstantState() {
        override fun newDrawable() = WaveformDrawable(peaks, height, rest, density)
        override fun getChangingConfigurations() = 0
    }

    override fun setAlpha(alpha: Int) = Unit

    override fun setColorFilter(colorFilter: ColorFilter?) = Unit

    @Deprecated("Deprecated in Java")
    override fun getOpacity(): Int = PixelFormat.TRANSLUCENT

    /** For a SeekBar: without a layer of its own the buffered part would move the bars too. */
    fun asProgress() = LayerDrawable(
        arrayOf(ColorDrawable(Color.TRANSPARENT), ColorDrawable(Color.TRANSPARENT), this)
    ).apply {
        setId(0, android.R.id.background)
        setId(1, android.R.id.secondaryProgress)
        setId(2, android.R.id.progress)
    }

    private companion object {
        const val BAR_DP = 2f
        const val STEP_DP = 3.5f
        const val HALF = 0.5f
        const val QUIETEST = 0.1f
        const val MAX_LEVEL = 10_000f
    }
}
