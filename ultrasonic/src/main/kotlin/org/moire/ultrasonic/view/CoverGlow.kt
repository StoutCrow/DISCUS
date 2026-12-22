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
import android.graphics.Paint
import android.graphics.PixelFormat
import android.graphics.RadialGradient
import android.graphics.Shader
import android.graphics.drawable.Drawable
import androidx.core.graphics.ColorUtils
import androidx.core.graphics.withTranslation
import kotlin.math.PI
import kotlin.math.sin

/**
 * The player's moving background: soft spots of the cover's colours that drift behind the
 * cover and fade out towards the controls. The gradients are built only when the colours
 * change; a frame just moves them.
 */
class CoverGlow : Drawable() {
    /** One spot: its resting place and how far it drifts, in parts of the width and height. */
    private class Spot(
        val x: Float,
        val y: Float,
        val drift: Float,
        val turns: Int,
        val strength: Int
    ) {
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    }

    // The lowest one sits behind the song's title, so it is the faintest. Whole turns per loop, so the loop has no visible seam.
    private val spots = listOf(
        Spot(x = 0.5f, y = 0.12f, drift = 0.10f, turns = 1, strength = 0x70),
        Spot(x = 0.1f, y = 0.10f, drift = 0.22f, turns = 1, strength = 0x70),
        Spot(x = 0.9f, y = 0.55f, drift = 0.20f, turns = 1, strength = 0x48)
    )
    private val basePaint = Paint()

    /** Where the drift is, 0 to 1; 1 is the same picture as 0. */
    var phase = 0f
        set(value) {
            field = value
            invalidateSelf()
        }

    private var colours: IntArray? = null

    /** Weaker colours, for when text lies on top of them. */
    var faint = false
        set(value) {
            if (field == value) return
            field = value
            colours?.let { setColours(basePaint.color, it) }
        }

    fun setColours(base: Int, colours: IntArray) {
        basePaint.color = base
        this.colours = colours
        spots.forEachIndexed { i, spot ->
            val colour = colours[i % colours.size]
            val strength = if (faint) spot.strength / FAINT_DIVISOR else spot.strength
            spot.paint.shader = RadialGradient(
                0f,
                0f,
                1f,
                ColorUtils.setAlphaComponent(colour, strength),
                ColorUtils.setAlphaComponent(colour, Color.TRANSPARENT),
                Shader.TileMode.CLAMP
            )
        }
        invalidateSelf()
    }

    override fun draw(canvas: Canvas) {
        val width = bounds.width().toFloat()
        val height = bounds.height().toFloat()
        canvas.drawRect(bounds, basePaint)
        spots.forEachIndexed { i, spot ->
            val angle = 2 * PI * (phase * spot.turns + i.toFloat() / spots.size)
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
        const val FAINT_DIVISOR = 3
        const val RADIUS = 0.95f
        const val RISE = 0.3f
    }
}
