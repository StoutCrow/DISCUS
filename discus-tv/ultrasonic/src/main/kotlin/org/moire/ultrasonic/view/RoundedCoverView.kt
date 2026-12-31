/*
 * RoundedCoverView.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.content.Context
import android.graphics.Canvas
import android.graphics.Outline
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PorterDuff
import android.graphics.PorterDuffXfermode
import android.graphics.drawable.Drawable
import android.util.AttributeSet
import android.view.View
import android.view.ViewOutlineProvider
import androidx.appcompat.widget.AppCompatImageView
import kotlin.math.min

/**
 * A whole cover with rounded corners, whatever its shape: wide ones are not cropped. As a [disc]
 * it is a record: round, with a thin ring at the edge and a hole in the middle.
 */
class RoundedCoverView(context: Context, attrs: AttributeSet?) :
    AppCompatImageView(context, attrs) {

    init {
        clipToOutline = true
        outlineProvider = object : ViewOutlineProvider() {
            override fun getOutline(view: View, outline: Outline) {
                val room = width - paddingLeft - paddingRight
                val tall = height - paddingTop - paddingBottom
                val imageWidth = drawable?.intrinsicWidth ?: 0
                val imageHeight = drawable?.intrinsicHeight ?: 0
                if (min(min(room, tall), min(imageWidth, imageHeight)) <= 0) return
                val scale = min(room.toFloat() / imageWidth, tall.toFloat() / imageHeight)
                val w = (imageWidth * scale).toInt()
                val h = (imageHeight * scale).toInt()
                val left = paddingLeft + (room - w) / 2
                val top = paddingTop + (tall - h) / 2
                val radius = CORNER_DP * resources.displayMetrics.density
                outline.setRoundRect(left, top, left + w, top + h, radius)
            }
        }
    }

    var disc = false
        set(value) {
            if (field == value) return
            field = value
            clipToOutline = !value
            scaleType = if (value) ScaleType.CENTER_CROP else ScaleType.FIT_CENTER
            // The layer lets the hole show the page, and turning it does not draw it again.
            setLayerType(if (value) LAYER_TYPE_HARDWARE else LAYER_TYPE_NONE, null)
            rotation = 0f
            invalidate()
        }

    private val outside = Path()
    private val eraser = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        xfermode = PorterDuffXfermode(PorterDuff.Mode.CLEAR)
    }
    private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = RING_DP * resources.displayMetrics.density
        color = RING_COLOUR
    }
    private var radius = 0f

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        radius = min(w - paddingLeft - paddingRight, h - paddingTop - paddingBottom) / 2f * DISC
        outside.reset()
        // Even-odd: the corners and the hole are "in", the disc between them is not.
        outside.fillType = Path.FillType.EVEN_ODD
        outside.addRect(0f, 0f, w.toFloat(), h.toFloat(), Path.Direction.CW)
        outside.addCircle(w / 2f, h / 2f, radius, Path.Direction.CW)
        outside.addCircle(w / 2f, h / 2f, radius * HOLE, Path.Direction.CW)
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        if (!disc || radius <= 0f) return
        canvas.drawPath(outside, eraser)
        val inside = ring.strokeWidth / 2
        canvas.drawCircle(width / 2f, height / 2f, radius - inside, ring)
        canvas.drawCircle(width / 2f, height / 2f, radius * INNER_RING, ring)
    }

    override fun setImageDrawable(drawable: Drawable?) {
        super.setImageDrawable(drawable)
        invalidateOutline()
    }

    companion object {
        private const val CORNER_DP = 12
        private const val RING_DP = 1.5f
        private const val RING_COLOUR = 0xC8FFFFFF.toInt()

        // Parts of the radius, after Monochrome's player.
        const val DISC = 0.94f
        private const val HOLE = 0.14f
        private const val INNER_RING = 0.22f
    }
}
