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
import android.graphics.Typeface
import android.graphics.drawable.Drawable
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import android.text.TextUtils
import android.util.AttributeSet
import android.view.animation.DecelerateInterpolator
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
    private var isOwned = false
    private var isWanted = false
    private var isBurnedCdr = false
    private var title = ""
    private var badge: String? = null
    private var words: StaticLayout? = null
    private var edge: Bitmap? = null
    private var unit = 1f

    /** How far it is taken off the shelf, from 0 to 1. */
    private var out = 0f
    private var pulledOut = false
    private var pulledToday = false
    private var taking: ValueAnimator? = null
    private var isQuiet = false
    private val settleBack = Runnable { setPulledOut(false) }

    private val restOut: Float get() = if (pulledToday) PULLED_TODAY_OUT else 0f

    init {
        // Its own bounds are used: the picture is only a part of what is drawn.
        scaleType = ScaleType.MATRIX
    }

    fun show(
        case: ShelfCase,
        title: String,
        badge: String?,
        isOwned: Boolean = false,
        isWanted: Boolean = false,
        isBurnedCdr: Boolean = false
    ) = set(
        case,
        title,
        badge,
        isEdge = false,
        isOwned = isOwned,
        isWanted = isWanted,
        isBurnedCdr = isBurnedCdr
    )

    /** [picture] is from [edgeOf], or null while that is being made. */
    fun showEdge(case: ShelfCase, picture: Bitmap?) {
        edge = picture
        set(case, "", null, isEdge = true, isOwned = false, isWanted = false, isBurnedCdr = false)
    }

    private fun set(
        case: ShelfCase,
        title: String,
        badge: String?,
        isEdge: Boolean,
        isOwned: Boolean,
        isWanted: Boolean,
        isBurnedCdr: Boolean
    ) {
        val isOther = case != this.case || isEdge != this.isEdge
        this.case = case
        this.title = title
        this.badge = badge
        this.isEdge = isEdge
        this.isOwned = isOwned
        this.isWanted = isWanted
        this.isBurnedCdr = isBurnedCdr
        words = null
        if (isOther) requestLayout() else invalidate()
    }

    /** Smoothly pulls this item out from the shelf or settles it back. */
    fun setPulledOut(pulled: Boolean) {
        removeCallbacks(settleBack)
        pulledOut = pulled
        animateOut(if (pulled || isPressed) 1f else restOut)
    }

    /** Marks this item as played today so it rests subtly pulled out on the shelf. */
    fun setPulledToday(today: Boolean) {
        if (pulledToday == today) return
        pulledToday = today
        if (!pulledOut && !isPressed) {
            out = restOut
            invalidate()
        }
    }

    /** Briefly pulls the item out on tap and settles it back. */
    fun pulsePullOut() {
        setPulledOut(true)
        postDelayed(settleBack, PULSE_HOLD_MS)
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
        val target = if (pulledOut ||
            drawableState.any { it == android.R.attr.state_pressed }
        ) {
            1f
        } else {
            restOut
        }
        animateOut(target)
    }

    private fun animateOut(target: Float) {
        if (target == out && taking == null) return
        taking?.cancel()
        taking = ValueAnimator.ofFloat(out, target).apply {
            duration = TAKE_MS
            interpolator = DecelerateInterpolator(1.6f)
            addUpdateListener {
                out = it.animatedValue as Float
                if (out == target) taking = null
                invalidate()
            }
            start()
        }
    }

    override fun onDetachedFromWindow() {
        removeCallbacks(settleBack)
        taking?.cancel()
        super.onDetachedFromWindow()
    }

    override fun onDraw(canvas: Canvas) {
        canvas.scale(unit, unit)
        if (isEdge) drawEdge(canvas) else drawFront(canvas)
    }

    private fun drawFront(canvas: Canvas) {
        val outline = form.outline
        // Subtle contact shadow where the case rests on the shelf plank.
        fill.color = CONTACT_SHADOW
        canvas.drawRect(
            outline.left + 1f,
            outline.bottom - 0.5f,
            outline.right - 1f,
            outline.bottom + 1.5f,
            fill
        )
        if (case == ShelfCase.RECORD) drawRecord(canvas)
        if (case == ShelfCase.CD && out > 0f) drawCdPeek(canvas)
        val tapeLift = if (case == ShelfCase.TAPE) -LIFT * out else 0f
        canvas.withTranslation(y = tapeLift) {
            fill.color = form.color
            drawRect(outline, fill)
            if (case == ShelfCase.CD) drawJewelTray(this)
            if (case == ShelfCase.CD && isBurnedCdr && drawable == null) {
                drawBurnedCdrCover(this, form.picture)
            } else {
                if (drawable == null || case == ShelfCase.TAPE) drawWords(this)
                drawPicture(this, form.picture)
            }
            if (case == ShelfCase.TAPE && drawable != null) {
                line.color = CREASE
                line.strokeWidth = 0.8f
                drawLine(
                    outline.left + 1f,
                    form.picture.bottom + 0.5f,
                    outline.right - 1f,
                    form.picture.bottom + 0.5f,
                    line
                )
            }
            drawCaseBevel(this, outline)
            if (isOwned || isWanted) drawOwnershipPip(this, outline)
        }
    }

    private fun drawCdPeek(canvas: Canvas) = canvas.withTranslation(x = CD_OUT * out) {
        fill.color = if (isBurnedCdr) CDR_SILVER else CD_SILVER
        drawCircle(CD_DISC_X, CD_DISC_Y, CD_DISC_R, fill)
        line.strokeWidth = 0.9f
        line.color = RIM
        drawCircle(CD_DISC_X, CD_DISC_Y, CD_DISC_R, line)
        fill.color = CD_HUB
        drawCircle(CD_DISC_X, CD_DISC_Y, CD_HUB_R, fill)
        fill.color = VINYL
        drawCircle(CD_DISC_X, CD_DISC_Y, CD_HOLE_R, fill)
    }

    private fun drawBurnedCdrCover(canvas: Canvas, into: RectF) {
        fill.color = CDR_BG
        canvas.drawRect(into, fill)
        val cx = into.centerX()
        val cy = into.centerY()
        val r = into.width() * 0.42f
        fill.color = CDR_SILVER
        canvas.drawCircle(cx, cy, r, fill)
        line.strokeWidth = 0.8f
        line.color = CDR_RIM
        canvas.drawCircle(cx, cy, r, line)
        fill.color = CDR_FROST
        canvas.drawCircle(cx, cy, r * 0.34f, fill)
        fill.color = CDR_BG
        canvas.drawCircle(cx, cy, r * 0.13f, fill)
        ink.color = SHARPIE_INK
        ink.typeface = Typeface.create("cursive", Typeface.BOLD)
        ink.textSize = 11.5f
        val shown = TextUtils.ellipsize(
            title,
            ink,
            r * 1.45f,
            TextUtils.TruncateAt.END
        )
        canvas.withTranslation(cx, cy - r * 0.50f) {
            rotate(-6f)
            val w = ink.measureText(shown, 0, shown.length)
            drawText(shown, 0, shown.length, -w / 2f, 0f, ink)
        }
        ink.typeface = Typeface.DEFAULT
    }

    private fun drawJewelTray(canvas: Canvas) {
        fill.color = CD_TRAY
        canvas.drawRect(CD_TRAY_AT, fill)
        fill.color = HINGE
        canvas.drawRect(HINGE_AT, fill)
        line.color = HINGE_RIDGE
        line.strokeWidth = 0.7f
        for (x in HINGE_RIDGES) {
            canvas.drawLine(x, HINGE_AT.top, x, HINGE_AT.bottom, line)
        }
    }

    private fun drawCaseBevel(canvas: Canvas, outline: RectF) {
        line.strokeWidth = 1f
        line.color = BEVEL_LIGHT
        canvas.drawLine(
            outline.left + 0.5f,
            outline.top + 0.5f,
            outline.right - 0.5f,
            outline.top + 0.5f,
            line
        )
        canvas.drawLine(
            outline.left + 0.5f,
            outline.top + 0.5f,
            outline.left + 0.5f,
            outline.bottom - 0.5f,
            line
        )
        line.color = BEVEL_DARK
        canvas.drawLine(
            outline.left + 0.5f,
            outline.bottom - 0.5f,
            outline.right - 0.5f,
            outline.bottom - 0.5f,
            line
        )
        canvas.drawLine(
            outline.right - 0.5f,
            outline.top + 0.5f,
            outline.right - 0.5f,
            outline.bottom - 0.5f,
            line
        )
        if (case != ShelfCase.RECORD) {
            line.color = FRAME
            canvas.drawRect(outline, line)
        }
    }

    private fun drawOwnershipPip(canvas: Canvas, outline: RectF) {
        val cx = outline.right - PIP_OFFSET
        val cy = outline.top + PIP_OFFSET
        fill.color = OWNED_RIM
        canvas.drawCircle(cx, cy, PIP_R + 1.2f, fill)
        if (isOwned) {
            fill.color = OWNED_DOT
            canvas.drawCircle(cx, cy, PIP_R, fill)
        } else {
            line.color = OWNED_DOT
            line.strokeWidth = 1.4f
            canvas.drawCircle(cx, cy, PIP_R - 0.5f, line)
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
        drawCircle(DISC_X, DISC_Y, GROOVE_INNER_R, line)
        fill.color = LABEL
        drawCircle(DISC_X, DISC_Y, LABEL_R, fill)
        line.color = LABEL_RING
        drawCircle(DISC_X, DISC_Y, LABEL_R - 1f, line)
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
                drawColor(SPINE_SHADE)
                fill.color = SPINE_SHINE
                drawRect(0f, 0f, 1.2f, place.bottom, fill)
                fill.color = SPINE_EDGE_SHADOW
                drawRect(place.right - 1.2f, 0f, place.right, place.bottom, fill)
                fill.color = SPINE_CAP_LIGHT
                drawRect(0f, 0f, place.right, 1f, fill)
                fill.color = SPINE_EDGE_SHADOW
                drawRect(0f, place.bottom - 1f, place.right, place.bottom, fill)
                ink.color = PALE
                ink.textSize = SMALL
                val length = place.height() - EDGE - MARK_ROOM
                val text = TextUtils.ellipsize(title, ink, length, TextUtils.TruncateAt.END)
                withTranslation(place.centerX(), EDGE) {
                    rotate(QUARTER)
                    drawText(text, 0, text.length, 0f, -(ink.ascent() + ink.descent()) / 2, ink)
                }
                if (isMarked) {
                    val cy = place.bottom - MARK_ROOM / 2
                    fill.color = OWNED_RIM
                    drawCircle(place.centerX(), cy, MARK_R + 1.1f, fill)
                    fill.color = OWNED_DOT
                    drawCircle(place.centerX(), cy, MARK_R, fill)
                }
            }
            return made
        }

        private const val HEIGHT = 146f

        /** How large a unit is from the side, where the width says nothing. */
        private const val EDGE_DP = 1.25f
        private const val TAKE_MS = 240L
        private const val PULSE_HOLD_MS = 280L
        private const val PULLED_TODAY_OUT = 0.42f
        private const val QUARTER = 90f

        // The record behind its sleeve, and how far it comes out.
        private const val DISC_X = 87f
        private const val DISC_Y = 80f
        private const val DISC_R = 62.5f
        private const val GROOVE_R = 47f
        private const val GROOVE_INNER_R = 34f
        private const val LABEL_R = 23f
        private const val HOLE_R = 3f
        private const val OUT = 17f
        private const val CD_OUT = 15f
        private const val CD_DISC_X = 96f
        private const val CD_DISC_Y = 81f
        private const val CD_DISC_R = 56f
        private const val CD_HUB_R = 16f
        private const val CD_HOLE_R = 6.5f
        private const val LIFT = 7f
        private const val CD_SILVER = 0xFFD9DEE6.toInt()
        private const val CD_HUB = 0x88FFFFFF.toInt()
        private const val CDR_BG = 0xFF1F242B.toInt()
        private const val CDR_SILVER = 0xFFD4EBF7.toInt()
        private const val CDR_RIM = 0xFF8AB5C9.toInt()
        private const val CDR_FROST = 0xFFEFF4F7.toInt()
        private const val SHARPIE_INK = 0xE6151B30.toInt()

        private const val EDGE = 6f
        private const val SMALL = 11f
        private const val MIDDLE = 13f
        private const val BADGE_HEIGHT = 20f
        private const val BADGE_LINE = 14f
        private const val MARK_ROOM = 16f
        private const val MARK_R = 3.6f
        private const val PIP_OFFSET = 9f
        private const val PIP_R = 3.8f

        private const val VINYL = 0xFF0A0A0B.toInt()
        private const val RIM = 0xFF77767A.toInt()
        private const val GROOVE = 0xFF414044.toInt()
        private const val LABEL = 0xFF8C3B2E.toInt()
        private const val LABEL_RING = 0x44F4F1EA
        private const val SLEEVE = 0xFF2A2926.toInt()
        private const val PAPER = 0xFFEDE8DC.toInt()
        private const val BADGE = 0xFF3F3C37.toInt()
        private const val CD_TRAY = 0x24FFFFFF
        private const val HINGE = 0x33FFFFFF
        private const val HINGE_RIDGE = 0x22FFFFFF
        private const val FRAME = 0x66FFFFFF
        private const val BEVEL_LIGHT = 0x2EFFF7EB
        private const val BEVEL_DARK = 0x38000000
        private const val CREASE = 0x2623211D
        private const val CONTACT_SHADOW = 0x44120A04
        private const val SPINE_SHADE = 0x881A140F.toInt()
        private const val SPINE_SHINE = 0x38FFF5E6
        private const val SPINE_EDGE_SHADOW = 0x44000000
        private const val SPINE_CAP_LIGHT = 0x26FFF5E6
        private const val OWNED_DOT = 0xFFE6A246.toInt()
        private const val OWNED_RIM = 0xCC1A140F.toInt()
        private const val PALE = 0xFFF4F1EA.toInt()
        private const val DARK = 0xFF23211D.toInt()
        private val CD_TRAY_AT = RectF(0f, 16f, 15f, HEIGHT)
        private val HINGE_AT = RectF(6f, 24f, 8f, 138f)
        private val HINGE_RIDGES = floatArrayOf(3.5f, 10.5f)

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
