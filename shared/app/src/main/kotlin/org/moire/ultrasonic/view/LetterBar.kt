/*
 * LetterBar.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.util.AttributeSet
import android.util.TypedValue
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.View
import androidx.appcompat.R as AppCompatR
import com.google.android.material.R as MaterialR
import com.google.android.material.color.MaterialColors
import kotlin.math.ceil

/** Letters down the edge of a list: a finger on them jumps to the names that start with it. */
class LetterBar(context: Context, attrs: AttributeSet?) : View(context, attrs) {
    var onLetter: (Int) -> Unit = {}
    var letters: List<String> = emptyList()
        set(value) {
            if (field == value) return
            field = value
            invalidate()
        }

    private var chosen = -1
    private val quiet = MaterialColors.getColor(this, MaterialR.attr.colorOnSurfaceVariant)
    private val accent = MaterialColors.getColor(this, AppCompatR.attr.colorPrimary)
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textAlign = Paint.Align.CENTER
        textSize = TypedValue.applyDimension(
            TypedValue.COMPLEX_UNIT_SP,
            TEXT_SP,
            resources.displayMetrics
        )
    }

    override fun onDraw(canvas: Canvas) {
        if (letters.isEmpty()) return
        val row = rowHeight()
        // On a low screen only some letters are written; the finger still finds the others.
        val step = ceil(paint.textSize * LINE / row).toInt().coerceAtLeast(1)
        val down = (row - paint.ascent() - paint.descent()) / 2
        letters.forEachIndexed { i, letter ->
            if (i % step != 0) return@forEachIndexed
            paint.color = if (i == chosen) accent else quiet
            canvas.drawText(letter, width / 2f, top() + i * row + down, paint)
        }
    }

    /** Few letters stay together in the middle. */
    private fun rowHeight() = minOf(height.toFloat() / letters.size, paint.textSize * WIDEST_LINE)

    private fun top() = (height - rowHeight() * letters.size) / 2

    @SuppressLint("ClickableViewAccessibility") // a shortcut for the finger; the list scrolls too
    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (letters.isEmpty()) return false
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE -> {
                parent.requestDisallowInterceptTouchEvent(true)
                val at = ((event.y - top()) / rowHeight()).toInt().coerceIn(letters.indices)
                if (at != chosen) {
                    chosen = at
                    performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
                    onLetter(at)
                    invalidate()
                }
            }

            else -> {
                chosen = -1
                invalidate()
            }
        }
        return true
    }

    private companion object {
        const val TEXT_SP = 11f
        const val LINE = 1.2f
        const val WIDEST_LINE = 1.9f
    }
}
