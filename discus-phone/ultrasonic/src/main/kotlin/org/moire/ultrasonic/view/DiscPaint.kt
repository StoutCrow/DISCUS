/*
 * DiscPaint.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.graphics.Canvas
import android.graphics.Outline
import android.graphics.Paint
import kotlin.math.min
import org.moire.ultrasonic.util.LayoutType

/**
 * Makes a record, a CD or a tape of an album's cover: the cover is drawn once, smaller, and a few
 * plain shapes go over it. No picture is made for it, so a screen full of them scrolls like covers.
 */
internal class DiscPaint(private val look: LayoutType) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)

    fun outline(outline: Outline, width: Int, height: Int) {
        if (look == LayoutType.TAPE) {
            val high = (width * TAPE_HEIGHT).toInt()
            val top = (height - high) / 2
            outline.setRoundRect(0, top, width, top + high, width * TAPE_CORNER)
        } else {
            outline.setOval(0, 0, width, height)
        }
    }

    fun draw(canvas: Canvas, width: Int, height: Int, cover: (Canvas) -> Unit) {
        val size = min(width, height).toFloat()
        when (look) {
            LayoutType.RECORD -> record(canvas, size, cover)
            LayoutType.CD -> cd(canvas, size, cover)
            else -> tape(canvas, size, cover)
        }
    }

    /** The cover is the label; what sticks out of the round label is under the vinyl. */
    private fun record(canvas: Canvas, size: Float, cover: (Canvas) -> Unit) {
        val middle = size / 2
        scaled(canvas, size, LABEL, middle, cover)
        ring(canvas, middle, size * LABEL / 2, middle, VINYL)
        ring(canvas, middle, middle - size * EDGE, middle, SHINE)
        GROOVES.forEach { ring(canvas, middle, size * it, size * it + size * GROOVE, SHINE) }
        dot(canvas, middle, size * SPINDLE, HOLE)
    }

    private fun cd(canvas: Canvas, size: Float, cover: (Canvas) -> Unit) {
        val middle = size / 2
        cover(canvas)
        ring(canvas, middle, middle - size * EDGE, middle, CLEAR)
        dot(canvas, middle, size * HUB, CLEAR)
        dot(canvas, middle, size * CD_HOLE, HOLE)
    }

    private fun tape(canvas: Canvas, size: Float, cover: (Canvas) -> Unit) {
        val middle = size / 2
        canvas.drawColor(SHELL)
        val saved = canvas.save()
        val high = size * PAPER_HEIGHT / 2
        val wide = size * PAPER / 2
        val up = middle - size * PAPER_UP
        canvas.clipRect(middle - wide, up - high, middle + wide, up + high)
        scaled(canvas, size, PAPER, up, cover)
        canvas.restoreToCount(saved)
        paint.style = Paint.Style.FILL
        paint.color = HOLE
        val window = size * WINDOW
        canvas.drawRoundRect(
            middle - window,
            up - window / WINDOW_FLAT,
            middle + window,
            up + window / WINDOW_FLAT,
            window,
            window,
            paint
        )
        listOf(-1, 1).forEach { side ->
            val at = middle + side * size * REEL_APART
            paint.color = REEL
            canvas.drawCircle(at, up, size * REEL_SIZE, paint)
            paint.color = HOLE
            canvas.drawCircle(at, up, size * REEL_SIZE / 2, paint)
        }
    }

    /** The cover at a [part] of its size, with its middle at the height [y]. */
    private fun scaled(
        canvas: Canvas,
        size: Float,
        part: Float,
        y: Float,
        cover: (Canvas) -> Unit
    ) {
        val saved = canvas.save()
        val middle = size / 2
        canvas.translate(0f, y - middle)
        canvas.scale(part, part, middle, middle)
        cover(canvas)
        canvas.restoreToCount(saved)
    }

    private fun ring(canvas: Canvas, middle: Float, from: Float, to: Float, color: Int) {
        paint.style = Paint.Style.STROKE
        paint.color = color
        paint.strokeWidth = to - from
        canvas.drawCircle(middle, middle, (from + to) / 2, paint)
    }

    private fun dot(canvas: Canvas, middle: Float, radius: Float, color: Int) {
        paint.style = Paint.Style.FILL
        paint.color = color
        canvas.drawCircle(middle, middle, radius, paint)
    }

    // Parts of the picture's width.
    private companion object {
        const val LABEL = 0.5f
        const val SPINDLE = 0.018f
        const val GROOVE = 0.004f
        val GROOVES = listOf(0.29f, 0.35f, 0.41f, 0.46f)
        const val VINYL = 0xFF23211E.toInt()
        const val SHINE = 0x33FFFFFF
        const val HOLE = 0xFF0C0B0A.toInt()

        const val EDGE = 0.012f
        const val HUB = 0.12f
        const val CD_HOLE = 0.055f
        const val CLEAR = 0xCCD9D7D2.toInt()

        const val TAPE_HEIGHT = 0.64f
        const val TAPE_CORNER = 0.035f
        const val SHELL = 0xFF2B2926.toInt()
        const val PAPER = 0.88f
        const val PAPER_HEIGHT = 0.42f
        const val PAPER_UP = 0.05f
        const val WINDOW = 0.27f
        const val WINDOW_FLAT = 3.2f
        const val REEL_APART = 0.17f
        const val REEL_SIZE = 0.06f
        const val REEL = 0xFFE8E4DB.toInt()
    }
}
