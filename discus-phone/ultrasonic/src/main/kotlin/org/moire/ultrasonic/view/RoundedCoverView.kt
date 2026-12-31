/*
 * RoundedCoverView.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.content.Context
import android.graphics.Canvas
import android.graphics.Matrix
import android.graphics.Outline
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PorterDuff
import android.graphics.PorterDuffXfermode
import android.graphics.Rect
import android.graphics.RectF
import android.graphics.SweepGradient
import android.graphics.drawable.Drawable
import android.util.AttributeSet
import android.view.View
import android.view.ViewOutlineProvider
import androidx.appcompat.widget.AppCompatImageView
import kotlin.math.min
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.UiMode
import org.moire.ultrasonic.util.UiModes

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
                val radius = cornerDp * resources.displayMetrics.density
                outline.setRoundRect(left, top, left + w, top + h, radius)
            }
        }
    }

    var cornerDp: Float = DEFAULT_CORNER_DP
        set(value) {
            if (field == value) return
            field = value
            invalidateOutline()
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

    var framed = false
        set(value) {
            if (field == value) return
            field = value
            invalidate()
        }

    private val outside = Path()
    private var fallbackCover: DefaultCoverDrawable? = null

    /** Sets a deterministic physical-media fallback for [album], [artist], and [title]. */
    fun setFallbackCover(album: String?, artist: String?, title: String? = null) {
        fallbackCover = DefaultCoverDrawable.forTrack(album, artist, title)
        if (drawable == null || drawable is DefaultCoverDrawable) {
            setImageDrawable(fallbackCover)
        }
    }

    /** Applies the configured fallback artwork if present. */
    fun applyFallbackCover() {
        fallbackCover?.let { setImageDrawable(it) }
    }

    override fun setImageResource(resId: Int) {
        val fallback = fallbackCover
        if (resId == R.drawable.unknown_album && fallback != null) {
            setImageDrawable(fallback)
            return
        }
        super.setImageResource(resId)
    }
    private val eraser = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        xfermode = PorterDuffXfermode(PorterDuff.Mode.CLEAR)
    }
    private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = RING_DP * resources.displayMetrics.density
        color = RING_COLOUR
    }
    private val sheenPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val sheenClip = Path()
    private val sheenMatrix = Matrix()
    private var sheenShader: SweepGradient? = null
    private var radius = 0f

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        radius = min(w - paddingLeft - paddingRight, h - paddingTop - paddingBottom) / 2f * DISC
        val cx = w / 2f
        val cy = h / 2f
        outside.reset()
        // Even-odd: the corners and the hole are "in", the disc between them is not.
        outside.fillType = Path.FillType.EVEN_ODD
        outside.addRect(0f, 0f, w.toFloat(), h.toFloat(), Path.Direction.CW)
        outside.addCircle(cx, cy, radius, Path.Direction.CW)
        outside.addCircle(cx, cy, radius * HOLE, Path.Direction.CW)

        sheenClip.reset()
        sheenClip.fillType = Path.FillType.EVEN_ODD
        sheenClip.addCircle(cx, cy, radius, Path.Direction.CW)
        sheenClip.addCircle(cx, cy, radius * INNER_RING, Path.Direction.CW)
        sheenShader = SweepGradient(
            cx,
            cy,
            intArrayOf(
                0x00FFFFFF,
                0x1A7CF0FF,
                0x1AE77CC0,
                0x00FFFFFF,
                0x18C8EE7A,
                0x1A5FA0F5,
                0x00FFFFFF
            ),
            floatArrayOf(0f, 0.12f, 0.22f, 0.36f, 0.58f, 0.72f, 0.88f)
        )
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        if (framed && !disc) drawFrame(canvas)
        if (!disc || radius <= 0f) return
        if (UiModes.current == UiMode.COMPLEX) {
            sheenShader?.let { shader ->
                sheenMatrix.setRotate(-rotation * 0.35f, width / 2f, height / 2f)
                shader.setLocalMatrix(sheenMatrix)
                sheenPaint.shader = shader
                canvas.save()
                canvas.clipPath(sheenClip)
                canvas.drawRect(0f, 0f, width.toFloat(), height.toFloat(), sheenPaint)
                canvas.restore()
            }
        }
        canvas.drawPath(outside, eraser)
        val inside = ring.strokeWidth / 2
        canvas.drawCircle(width / 2f, height / 2f, radius - inside, ring)
        canvas.drawCircle(width / 2f, height / 2f, radius * INNER_RING, ring)
    }

    /** Along the outline that cuts the corners. */
    private fun drawFrame(canvas: Canvas) {
        val outline = Outline()
        outlineProvider.getOutline(this, outline)
        val place = Rect()
        if (!outline.getRect(place)) return
        val half = ring.strokeWidth
        ring.strokeWidth = half * 2
        val corner = outline.radius
        canvas.drawRoundRect(RectF(place), corner, corner, ring)
        ring.strokeWidth = half
    }

    override fun setImageDrawable(drawable: Drawable?) {
        super.setImageDrawable(drawable)
        invalidateOutline()
    }

    companion object {
        const val DEFAULT_CORNER_DP = 12f
        private const val RING_DP = 1.5f
        private const val RING_COLOUR = 0xC8FFFFFF.toInt()

        // Parts of the radius, leaving clean inset so spinning edges never clip.
        const val DISC = 0.92f
        private const val HOLE = 0.14f
        private const val INNER_RING = 0.22f
    }
}
