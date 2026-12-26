/*
 * ShelfPicture.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.drawable.Drawable
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import android.text.TextUtils
import android.util.AttributeSet
import androidx.appcompat.widget.AppCompatImageView
import androidx.core.graphics.applyCanvas
import androidx.core.graphics.createBitmap
import androidx.core.graphics.withClip
import androidx.core.graphics.withTranslation
import kotlin.math.ceil
import kotlin.math.max

/** What a thing on the shelf is kept in. */
enum class ShelfCase { RECORD, CD, TAPE, BOX }

/**
 * A record in its sleeve, a CD or tape in its case, or the box of a movie or game, with its
 * picture on it; or one of these from the side, in the colors of the picture. All of it stands on
 * the bottom of this view. Drawn in units of which a case is [HEIGHT] high.
 */
class ShelfPicture(context: Context, attrs: AttributeSet?) : AppCompatImageView(context, attrs) {
    /** [width]: of the place it has, with the room beside it. */
    private class Form(
        val width: Float,
        val outline: RectF,
        val picture: RectF,
        val color: Int,
        val edgeWidth: Float = 0f,
        val edgeHeight: Float = 0f
    ) {
        fun edge() = RectF(0f, HEIGHT - edgeHeight, edgeWidth, HEIGHT)
    }

    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val line = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val ink = TextPaint(Paint.ANTI_ALIAS_FLAG)

    private var case = ShelfCase.RECORD
    private val form get() = FORMS.getValue(case)
    private var isEdge = false
    private var title = ""
    private var badge: String? = null
    private var words: StaticLayout? = null
    private var edge: Bitmap? = null
    private var unit = 1f

    /** How far it is taken off the shelf, from 0 to 1. */
    private var out = 0f
    private var taking: ValueAnimator? = null
    private var isQuiet = false

    init {
        // Its own bounds are used: the picture is only a part of what is drawn.
        scaleType = ScaleType.MATRIX
    }

    fun show(case: ShelfCase, title: String, badge: String?) =
        set(case, title, badge, isEdge = false)

    /** [picture] is from [edgeOf], or null while that is being made. */
    fun showEdge(case: ShelfCase, picture: Bitmap?) {
        edge = picture
        set(case, "", null, isEdge = true)
    }

    private fun set(case: ShelfCase, title: String, badge: String?, isEdge: Boolean) {
        val isOther = case != this.case || isEdge != this.isEdge
        this.case = case
        this.title = title
        this.badge = badge
        this.isEdge = isEdge
        words = null
        if (isOther) requestLayout() else invalidate()
    }

    /** The size does not depend on the picture, so a list needs no new layout for each. */
    override fun setImageDrawable(drawable: Drawable?) {
        isQuiet = true
        super.setImageDrawable(drawable)
        isQuiet = false
    }

    override fun requestLayout() {
        if (!isQuiet) super.requestLayout()
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val width = MeasureSpec.getSize(widthMeasureSpec)
        unit = if (isEdge) EDGE_DP * resources.displayMetrics.density else width / form.width
        setMeasuredDimension(width, ceil(HEIGHT * unit).toInt())
    }

    override fun drawableStateChanged() {
        super.drawableStateChanged()
        val target = if (drawableState.any { it == android.R.attr.state_pressed }) 1f else 0f
        if (target == out && taking == null) return
        taking?.cancel()
        taking = ValueAnimator.ofFloat(out, target).apply {
            duration = TAKE_MS
            addUpdateListener {
                out = it.animatedValue as Float
                if (out == target) taking = null
                invalidate()
            }
            start()
        }
    }

    override fun onDraw(canvas: Canvas) {
        canvas.scale(unit, unit)
        if (isEdge) drawEdge(canvas) else drawFront(canvas)
    }

    private fun drawFront(canvas: Canvas) {
        if (case == ShelfCase.RECORD) drawRecord(canvas)
        fill.color = form.color
        canvas.drawRect(form.outline, fill)
        if (case == ShelfCase.CD) {
            fill.color = HINGE
            canvas.drawRect(HINGE_AT, fill)
        }
        if (drawable == null || case == ShelfCase.TAPE) drawWords(canvas)
        drawPicture(canvas, form.picture)
        if (case != ShelfCase.RECORD) {
            line.color = FRAME
            line.strokeWidth = 1f
            canvas.drawRect(form.outline, line)
        }
    }

    private fun drawRecord(canvas: Canvas) = canvas.withTranslation(x = OUT * out) {
        fill.color = VINYL
        drawCircle(DISC_X, DISC_Y, DISC_R, fill)
        line.strokeWidth = 1f
        line.color = RIM
        drawCircle(DISC_X, DISC_Y, DISC_R, line)
        line.color = GROOVE
        drawCircle(DISC_X, DISC_Y, GROOVE_R, line)
        fill.color = LABEL
        drawCircle(DISC_X, DISC_Y, LABEL_R, fill)
        fill.color = VINYL
        drawCircle(DISC_X, DISC_Y, HOLE_R, fill)
    }

    /** The name, on what has no picture and on the paper of a tape. */
    private fun drawWords(canvas: Canvas) {
        val isTape = case == ShelfCase.TAPE
        val room = RectF(form.outline)
        if (isTape) room.top = form.picture.bottom
        badge?.let {
            fill.color = BADGE
            canvas.drawRect(room.left, room.top, room.right, room.top + BADGE_HEIGHT, fill)
            ink.color = PALE
            ink.textSize = SMALL
            val shown = TextUtils.ellipsize(
                it,
                ink,
                room.width() - 2 * EDGE,
                TextUtils.TruncateAt.END
            )
            canvas.drawText(
                shown,
                0,
                shown.length,
                room.left + EDGE,
                room.top + BADGE_LINE,
                ink
            )
            room.top += BADGE_HEIGHT
        }
        room.inset(EDGE, EDGE)
        ink.color = if (isTape) DARK else PALE
        ink.textSize = if (isTape) SMALL else MIDDLE
        val text = words ?: StaticLayout.Builder
            .obtain(title, 0, title.length, ink, room.width().toInt())
            .setAlignment(
                if (isTape) Layout.Alignment.ALIGN_NORMAL else Layout.Alignment.ALIGN_CENTER
            )
            .setMaxLines(max(1, (room.height() / ink.fontSpacing).toInt()))
            .setEllipsize(TextUtils.TruncateAt.END)
            .build().also { words = it }
        val top = if (isTape) room.top else room.centerY() - text.height / 2f
        canvas.withTranslation(room.left, top) { text.draw(this) }
    }

    private fun drawEdge(canvas: Canvas) {
        canvas.translate(0f, -LIFT * out)
        val place = form.edge()
        val made = edge
        if (made == null) {
            fill.color = form.color
            canvas.drawRect(place, fill)
        } else {
            canvas.drawBitmap(made, null, place, fill)
        }
    }

    private fun drawPicture(canvas: Canvas, into: RectF) {
        val picture = drawable ?: return
        val wide = picture.intrinsicWidth
        val high = picture.intrinsicHeight
        if (wide <= 0 || high <= 0) return
        picture.setBounds(0, 0, wide, high)
        val size = max(into.width() / wide, into.height() / high)
        canvas.withClip(into) {
            translate(into.centerX() - wide * size / 2, into.centerY() - high * size / 2)
            scale(size, size)
            picture.draw(this)
        }
    }

    companion object {
        /**
         * A case from the side in the colors of its [cover], as one picture. Not on the main
         * thread: there are some fifty on the screen, and a row of them comes in at once.
         */
        fun edgeOf(
            case: ShelfCase,
            title: String,
            isMarked: Boolean,
            cover: Bitmap?,
            density: Float
        ): Bitmap {
            val form = FORMS.getValue(case)
            val unit = EDGE_DP * density
            val place = RectF(0f, 0f, form.edgeWidth, form.edgeHeight)
            val fill = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
            val ink = TextPaint(Paint.ANTI_ALIAS_FLAG)
            val made = createBitmap(
                (place.width() * unit).toInt(),
                (place.height() * unit).toInt(),
                Bitmap.Config.RGB_565
            )
            made.applyCanvas {
                scale(unit, unit)
                drawColor(form.color)
                cover?.let { drawBitmap(it, null, place, fill) }
                drawColor(SHADE)
                fill.color = SHINE
                drawRect(0f, 0f, 1f, place.bottom, fill)
                ink.color = PALE
                ink.textSize = SMALL
                val length = place.height() - EDGE - MARK_ROOM
                val text = TextUtils.ellipsize(title, ink, length, TextUtils.TruncateAt.END)
                withTranslation(place.centerX(), EDGE) {
                    rotate(QUARTER)
                    drawText(text, 0, text.length, 0f, -(ink.ascent() + ink.descent()) / 2, ink)
                }
                if (isMarked) {
                    fill.color = PALE
                    drawCircle(place.centerX(), place.bottom - MARK_ROOM / 2, MARK_R, fill)
                }
            }
            return made
        }

        private const val HEIGHT = 146f

        /** How large a unit is from the side, where the width says nothing. */
        private const val EDGE_DP = 1.25f
        private const val TAKE_MS = 180L
        private const val QUARTER = 90f

        // The record behind its sleeve, and how far it comes out.
        private const val DISC_X = 87f
        private const val DISC_Y = 80f
        private const val DISC_R = 62.5f
        private const val GROOVE_R = 47f
        private const val LABEL_R = 23f
        private const val HOLE_R = 3f
        private const val OUT = 17f
        private const val LIFT = 4f

        private const val EDGE = 6f
        private const val SMALL = 11f
        private const val MIDDLE = 13f
        private const val BADGE_HEIGHT = 20f
        private const val BADGE_LINE = 14f
        private const val MARK_ROOM = 14f
        private const val MARK_R = 3f

        private const val VINYL = 0xFF0A0A0B.toInt()
        private const val RIM = 0xFF77767A.toInt()
        private const val GROOVE = 0xFF414044.toInt()
        private const val LABEL = 0xFF8C3B2E.toInt()
        private const val SLEEVE = 0xFF2A2926.toInt()
        private const val PAPER = 0xFFEDE8DC.toInt()
        private const val BADGE = 0xFF3F3C37.toInt()
        private const val HINGE = 0x33FFFFFF
        private const val FRAME = 0x66FFFFFF
        private const val SHADE = 0x99000000.toInt()
        private const val SHINE = 0x40FFFFFF
        private const val PALE = 0xFFF4F1EA.toInt()
        private const val DARK = 0xFF23211D.toInt()
        private val HINGE_AT = RectF(6f, 24f, 8f, 138f)

        // The sizes of Disctop's shelf.
        private val FORMS = mapOf(
            ShelfCase.RECORD to Form(
                168f,
                RectF(0f, 14f, 132f, HEIGHT),
                RectF(0f, 14f, 132f, HEIGHT),
                SLEEVE,
                26f,
                140f
            ),
            ShelfCase.CD to Form(
                168f,
                RectF(0f, 16f, 144f, HEIGHT),
                RectF(15f, 17f, 143f, 145f),
                SLEEVE,
                22f,
                128f
            ),
            ShelfCase.TAPE to Form(
                168f,
                RectF(0f, 2f, 92f, HEIGHT),
                RectF(1f, 3f, 91f, 93f),
                PAPER,
                30f,
                120f
            ),
            ShelfCase.BOX to Form(
                120f,
                RectF(0f, 2f, 102f, HEIGHT),
                RectF(1f, 3f, 101f, 145f),
                SLEEVE
            )
        )
    }
}
