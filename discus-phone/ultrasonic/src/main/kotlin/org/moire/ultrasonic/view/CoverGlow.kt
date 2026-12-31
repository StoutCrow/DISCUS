/*
 * CoverGlow.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ColorFilter
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.RadialGradient
import android.graphics.Rect
import android.graphics.Shader
import android.graphics.drawable.Drawable
import androidx.core.graphics.ColorUtils
import androidx.core.graphics.withClip
import androidx.core.graphics.withTranslation
import kotlin.math.PI
import kotlin.math.sin

/**
 * The player's background: two colours of the cover run from the top of the screen to the
 * bottom. With [drifts] on, soft spots of the same colours move over it. The
 * gradients are built only when the colours change; a frame just moves them.
 */
class CoverGlow : Drawable() {
    /** One spot: its resting place and how far it drifts, in parts of the width and height. */
    private class Spot(val x: Float, val y: Float, val drift: Float, val colour: Int) {
        val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.DITHER_FLAG)
    }

    private val spots = listOf(
        Spot(x = 0.1f, y = 0.10f, drift = 0.22f, colour = MAIN),
        Spot(x = 0.9f, y = 0.35f, drift = 0.20f, colour = LOWER),
        Spot(x = 0.2f, y = 0.80f, drift = 0.20f, colour = UPPER)
    )
    private val basePaint = Paint(Paint.DITHER_FLAG)
    private var colours: IntArray? = null

    /** Where the drift is, 0 to 1; 1 is the same picture as 0. */
    var phase = 0f
        set(value) {
            field = value
            invalidateSelf()
        }

    var drifts = false
        set(value) {
            if (field == value) return
            field = value
            build()
        }

    /** The player is a card with round top corners, this far below the screen's top. */
    var cardTop = 0f
    var corner = 0f
    private val card = Path()

    /** How far down the card is pulled. */
    var pull = 0f
        set(value) {
            field = value
            invalidateSelf()
        }
    private val behindPaint = Paint(Paint.FILTER_BITMAP_FLAG)

    /** Main colour, then those of the top and the bottom; already safe for text. */
    fun setColours(newColours: IntArray) {
        colours = newColours
        build()
    }

    override fun onBoundsChange(bounds: Rect) = build()

    private fun build() {
        val now = colours ?: return
        if (bounds.isEmpty) return
        val top = bounds.top + cardTop
        card.reset()
        card.addRoundRect(
            bounds.left.toFloat(),
            top,
            bounds.right.toFloat(),
            // The bottom corners lie below the screen.
            bounds.bottom + corner,
            corner,
            corner,
            Path.Direction.CW
        )
        basePaint.shader = LinearGradient(
            0f,
            top,
            0f,
            bounds.bottom.toFloat(),
            now[UPPER],
            now[LOWER],
            Shader.TileMode.CLAMP
        )
        if (drifts) {
            spots.forEach {
                val colour = now[it.colour]
                it.paint.shader = RadialGradient(
                    0f,
                    0f,
                    1f,
                    ColorUtils.setAlphaComponent(colour, SPOT_ALPHA),
                    ColorUtils.setAlphaComponent(colour, 0),
                    Shader.TileMode.CLAMP
                )
            }
        }
        invalidateSelf()
    }

    override fun draw(canvas: Canvas) {
        canvas.drawColor(Color.BLACK)
        if (pull > 0f) drawBehind(canvas)
        canvas.withTranslation(y = pull) {
            drawPath(card, basePaint)
            if (drifts) withClip(card) { drawSpots(this) }
        }
    }

    /** The screen below comes out of the dark as the card leaves it. */
    private fun drawBehind(canvas: Canvas) {
        val picture = BehindPlayer.picture ?: return
        val covered = (1 - pull / bounds.height()).coerceIn(0f, 1f)
        behindPaint.alpha = (OPAQUE * (1 - covered * covered)).toInt()
        canvas.drawBitmap(picture, null, bounds, behindPaint)
    }

    private fun drawSpots(canvas: Canvas) {
        val width = bounds.width().toFloat()
        val height = bounds.height().toFloat()
        spots.forEachIndexed { i, spot ->
            val angle = 2 * PI * (phase + i.toFloat() / spots.size)
            val x = (spot.x + spot.drift * sin(angle).toFloat()) * width
            val y = (spot.y + spot.drift * RISE * sin(angle * 2).toFloat()) * height
            canvas.withTranslation(bounds.left + x, bounds.top + y) {
                scale(width * RADIUS, width * RADIUS)
                drawCircle(0f, 0f, 1f, spot.paint)
            }
        }
    }

    override fun setAlpha(alpha: Int) = Unit

    override fun setColorFilter(colorFilter: ColorFilter?) = Unit

    @Deprecated("Deprecated in Java")
    override fun getOpacity(): Int = PixelFormat.OPAQUE

    private companion object {
        const val MAIN = 0
        const val UPPER = 1
        const val LOWER = 2
        const val SPOT_ALPHA = 0xD0
        const val OPAQUE = 255
        const val RADIUS = 0.95f
        const val RISE = 0.3f
    }
}
