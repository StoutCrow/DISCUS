/*
 * TvDisc.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.SweepGradient
import android.graphics.Typeface
import android.util.AttributeSet
import android.view.View
import android.widget.FrameLayout
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.util.BooleanSetting
import org.moire.ultrasonic.util.StringSetting
import org.moire.ultrasonic.view.analog.AnalogLook
import org.moire.ultrasonic.view.analog.CdSheenView

/** Lighting mood for the TV disc shelf and cards. */
enum class ShelfMood(val key: String, val label: Int, val backdropColor: Int) {
    WARM("warm", R.string.tv_mood_warm, 0xFF1A1410.toInt()),
    STUDIO("studio", R.string.tv_mood_studio, 0xFF15171C.toInt()),
    DARKROOM("darkroom", R.string.tv_mood_darkroom, 0xFF0A0A0D.toInt());

    companion object {
        fun parse(key: String?) = entries.firstOrNull { it.key == key } ?: STUDIO
    }
}

/** How the Library shows its albums. */
enum class AlbumsView(val label: Int) {
    COVERS(R.string.tv_view_covers),
    DISCS(R.string.tv_view_discs),
    LIST(R.string.tv_view_list);

    companion object {
        private var key by StringSetting("tv_albums_view", COVERS.name)
        private var disc by StringSetting("tv_disc_kind", AnalogLook.VINYL.key)
        private var moodKey by StringSetting("tv_shelf_mood", ShelfMood.STUDIO.key)

        var chosen: AlbumsView
            get() = entries.firstOrNull { it.name == key } ?: COVERS
            set(value) {
                key = value.name
            }

        /** In Discs, edge-on like a shelf instead of the fronts. */
        var spines by BooleanSetting("tv_disc_spines", false)

        /** Which disc the albums are shown as. */
        var kind: AnalogLook
            get() = AnalogLook.parse(disc)
            set(value) {
                disc = value.key
            }

        var mood: ShelfMood
            get() = ShelfMood.parse(moodKey)
            set(value) {
                moodKey = value.key
            }

        fun isMixtape(album: Album?): Boolean {
            if (album == null) return false
            val text = listOfNotNull(
                album.title,
                album.album,
                album.name,
                album.genre,
                album.artist
            )
                .joinToString(" ")
                .lowercase()
            return "mixtape" in text || "cd-r" in text || "cdr" in text || "bootleg" in text
        }

        fun label(kind: AnalogLook) = when (kind) {
            AnalogLook.VINYL -> R.string.tv_records
            AnalogLook.CD -> R.string.tv_cds
            AnalogLook.CASSETTE -> R.string.tv_tapes
        }
    }
}

/**
 * An album as a record, a CD or a tape: its only child, the cover, is the front of the case, and
 * the disc looks out of it on the right. It slides further out while the remote is on it.
 */
@Suppress("MagicNumber") // a drawing, in shares of its width
class TvDisc @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) :
    FrameLayout(context, attrs) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val case = RectF()
    private val front = RectF()
    private var shine: Shader? = null
    private var glass: Shader? = null
    private var slide: ValueAnimator? = null

    /** From 0, in its case, to 1. */
    private var out = 0f
    private var goal = 0f
    private var sheenView: CdSheenView? = null

    /** Keeps the disc slid out even when this view itself does not hold focus. */
    var peek = false
        set(value) {
            if (field == value) return
            field = value
            updateSlide()
        }

    fun setSheenActive(active: Boolean, enhanced: Boolean = false) {
        if (!active) {
            sheenView?.setActive(false)
            return
        }
        val sheen = sheenView ?: CdSheenView(context).apply {
            visibility = View.INVISIBLE
            onFrame = { invalidate() }
            sheenView = this
            addView(this, 0)
        }
        sheen.enhanced = enhanced
        sheen.setActive(true)
    }

    var kind = AnalogLook.VINYL
        set(value) {
            if (field == value) return
            field = value
            measureCase()
            requestLayout()
            invalidate()
        }

    /** Burned mixtape Sharpie CD-R look when [kind] is [AnalogLook.CD]. */
    var burned = false
        set(value) {
            if (field == value) return
            field = value
            measureCase()
            invalidate()
        }

    var burnedLabel: String = ""
        set(value) {
            if (field == value) return
            field = value
            invalidate()
        }

    private val sharpiePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = SHARPIE_INK
        typeface = Typeface.create("sans-serif-medium", Typeface.ITALIC)
        textAlign = Paint.Align.CENTER
    }

    init {
        setWillNotDraw(false)
        clipChildren = false
        clipToPadding = false
        isDuplicateParentStateEnabled = true
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) = measureCase()

    private fun measureCase() {
        val all = width.toFloat()
        if (all == 0f) return
        when (kind) {
            AnalogLook.VINYL -> {
                case.set(0f, all * 0.09f, all * 0.82f, all * 0.91f)
                front.set(case)
                val clear = Color.TRANSPARENT
                val light = 0x40FFFFFF
                shine = SweepGradient(
                    0f,
                    0f,
                    intArrayOf(clear, light, clear, clear, light, clear, clear),
                    floatArrayOf(0.28f, 0.36f, 0.44f, 0.78f, 0.86f, 0.94f, 1f)
                )
            }

            AnalogLook.CD -> {
                case.set(all * 0.01f, all * 0.1f, all * 0.84f, all * 0.9f)
                front.set(all * 0.085f, all * 0.112f, all * 0.83f, all * 0.888f)
                shine = SweepGradient(0f, 0f, if (burned) CDR_SILVER else SILVER, null)
            }

            AnalogLook.CASSETTE -> {
                case.set(all * 0.14f, all * 0.01f, all * 0.76f, all * 0.99f)
                front.set(all * 0.19f, all * 0.03f, all * 0.745f, all * 0.585f)
                shine = null
            }
        }
        glass = LinearGradient(
            case.left,
            case.top,
            case.right,
            case.bottom,
            intArrayOf(0x38FFFFFF, 0x0AFFFFFF, Color.TRANSPARENT, 0x14FFFFFF),
            floatArrayOf(0f, 0.34f, 0.35f, 1f),
            Shader.TileMode.CLAMP
        )
    }

    override fun onLayout(changed: Boolean, left: Int, top: Int, right: Int, bottom: Int) {
        sheenView?.let { sheen ->
            val diameter = (width * 0.72f).toInt().coerceAtLeast(1)
            sheen.measure(exactly(diameter.toFloat()), exactly(diameter.toFloat()))
            sheen.layout(0, 0, sheen.measuredWidth, sheen.measuredHeight)
        }
        val cover = (0 until childCount)
            .map(::getChildAt)
            .firstOrNull { it !== sheenView } ?: return
        cover.measure(exactly(front.width()), exactly(front.height()))
        val x = front.left.toInt()
        val y = front.top.toInt()
        cover.layout(x, y, x + cover.measuredWidth, y + cover.measuredHeight)
    }

    private fun exactly(length: Float) =
        MeasureSpec.makeMeasureSpec(length.toInt(), MeasureSpec.EXACTLY)

    override fun drawableStateChanged() {
        super.drawableStateChanged()
        updateSlide()
    }

    private fun updateSlide() {
        val wanted = if (peek || android.R.attr.state_focused in drawableState) 1f else 0f
        if (wanted == goal) return
        goal = wanted
        slide?.cancel()
        slide = ValueAnimator.ofFloat(out, wanted).apply {
            duration = SLIDE_MS
            addUpdateListener {
                out = it.animatedValue as Float
                invalidate()
            }
            start()
        }
    }

    override fun onDetachedFromWindow() {
        slide?.cancel()
        sheenView?.setActive(false)
        out = goal
        super.onDetachedFromWindow()
    }

    override fun onDraw(canvas: Canvas) {
        when (kind) {
            AnalogLook.VINYL -> record(canvas)
            AnalogLook.CD -> cd(canvas)
            AnalogLook.CASSETTE -> tape(canvas)
        }
        paint.color = if (kind == AnalogLook.CASSETTE) PAPER else CASE
        canvas.drawRoundRect(case, width * 0.012f, width * 0.012f, paint)
        if (kind == AnalogLook.CASSETTE) lines(canvas)
    }

    /** The light on the case, and the hinge of a CD's. */
    override fun dispatchDraw(canvas: Canvas) {
        super.dispatchDraw(canvas)
        if (kind == AnalogLook.VINYL) {
            fill(EDGE) {
                canvas.drawRect(case.right - width * 0.008f, case.top, case.right, case.bottom, it)
            }
            return
        }
        // The shader takes the paint's own alpha, so the last colour must not stay on it.
        paint.color = Color.WHITE
        paint.shader = glass
        canvas.drawRoundRect(case, width * 0.012f, width * 0.012f, paint)
        paint.shader = null
        if (kind == AnalogLook.CD) {
            val step = case.height() / RIDGES
            for (i in 0 until RIDGES) {
                fill(RIDGE) {
                    val y = case.top + i * step
                    canvas.drawRect(width * 0.012f, y, width * 0.06f, y + step * 0.4f, it)
                }
            }
        }
    }

    private inline fun fill(colour: Int, draw: (Paint) -> Unit) {
        paint.color = colour
        draw(paint)
    }

    /** The disc's middle when its right edge looks [rest] out of the case, or [far] with focus. */
    private inline fun atDisc(
        canvas: Canvas,
        radius: Float,
        rest: Float,
        far: Float,
        draw: () -> Unit
    ) {
        val edge = case.right + width * (rest + (far - rest) * out)
        canvas.save()
        canvas.translate(edge - radius, case.centerY())
        draw()
        canvas.restore()
    }

    private fun shine(canvas: Canvas, radius: Float) {
        paint.color = Color.WHITE
        paint.shader = shine
        canvas.drawCircle(0f, 0f, radius, paint)
        paint.shader = null
    }

    private fun record(canvas: Canvas) {
        val radius = width * 0.37f
        atDisc(canvas, radius, 0.06f, 0.14f) {
            fill(BLACK) { canvas.drawCircle(0f, 0f, radius, it) }
            paint.style = Paint.Style.STROKE
            paint.strokeWidth = width * 0.003f
            for (i in 0 until GROOVES) {
                fill(GROOVE) { canvas.drawCircle(0f, 0f, radius * (0.97f - i * 0.045f), it) }
            }
            paint.style = Paint.Style.FILL
            shine(canvas, radius)
        }
    }

    private fun cd(canvas: Canvas) {
        val radius = width * 0.36f
        atDisc(canvas, radius, 0.05f, 0.125f) {
            shine(canvas, radius)
            sheenView?.let { sheen ->
                canvas.save()
                canvas.translate(-radius, -radius)
                sheen.draw(canvas)
                canvas.restore()
            }
            if (burned) {
                paint.style = Paint.Style.STROKE
                paint.strokeWidth = width * 0.008f
                fill(CDR_RING) { canvas.drawCircle(0f, 0f, radius * 0.34f, it) }
                paint.style = Paint.Style.FILL
                sharpiePaint.textSize = width * 0.055f
                val text = burnedLabel.ifBlank { "MIX CD-R" }.take(14)
                canvas.save()
                canvas.rotate(-14f)
                canvas.drawText(text, 0f, -radius * 0.50f, sharpiePaint)
                sharpiePaint.strokeWidth = width * 0.007f
                canvas.drawLine(
                    -radius * 0.42f,
                    -radius * 0.41f,
                    radius * 0.42f,
                    -radius * 0.41f,
                    sharpiePaint
                )
                canvas.restore()
            }
            paint.style = Paint.Style.STROKE
            paint.strokeWidth = width * 0.006f
            fill(RIM) { canvas.drawCircle(0f, 0f, radius - width * 0.003f, it) }
            paint.style = Paint.Style.FILL
        }
    }

    private fun tape(canvas: Canvas) {
        val right = case.right + width * (0.04f + 0.14f * out)
        val round = width * 0.02f
        val top = case.top + width * 0.03f
        val foot = case.bottom - width * 0.03f
        fill(SHELL) {
            canvas.drawRoundRect(case.left + width * 0.05f, top, right, foot, round, round, it)
        }
        val inner = right - width * 0.1f
        val hole = width * 0.012f
        fill(SHELL_EDGE) {
            canvas.drawRect(
                inner,
                top + width * 0.13f,
                inner + width * 0.01f,
                foot - width * 0.13f,
                it
            )
            canvas.drawCircle(right - width * 0.03f, top + width * 0.04f, hole, it)
            canvas.drawCircle(right - width * 0.03f, foot - width * 0.04f, hole, it)
        }
    }

    /** What is written on the paper under a tape's cover. */
    private fun lines(canvas: Canvas) {
        fill(FOLD) {
            val x = case.left + width * 0.04f
            canvas.drawRect(x, case.top, x + width * 0.006f, case.bottom, it)
        }
        fill(STRIPE) {
            val y = front.bottom + width * 0.03f
            canvas.drawRect(front.left, y, front.right, y + width * 0.045f, it)
        }
        for (i in 0 until LINES) {
            fill(LINE) {
                val y = front.bottom + width * (0.13f + i * 0.055f)
                val inset = width * 0.02f
                canvas.drawRect(front.left + inset, y, front.right - inset, y + width * 0.006f, it)
            }
        }
    }

    private companion object {
        const val SLIDE_MS = 180L
        const val GROOVES = 11
        const val RIDGES = 14
        const val LINES = 5
        const val CASE = 0xFF26282B.toInt()
        const val PAPER = 0xFFE6DFD0.toInt()
        const val EDGE = 0x50000000
        const val RIDGE = 0x66FFFFFF
        const val BLACK = 0xFF0C0C0D.toInt()
        const val GROOVE = 0x1CFFFFFF
        const val RIM = 0x99FFFFFF.toInt()
        const val SHELL = 0xFF3A3B40.toInt()
        const val SHELL_EDGE = 0xFF6E7076.toInt()
        const val FOLD = 0x26000000
        const val LINE = 0x40000000
        const val STRIPE = 0xFFC9793F.toInt()
        const val SHARPIE_INK = 0xDD14161A.toInt()
        const val CDR_RING = 0x552E5B4F
        val CDR_SILVER = intArrayOf(
            0xFFD4DEC9.toInt(),
            0xFFEEF4E6.toInt(),
            0xFFB8D4C2.toInt(),
            0xFFDCE8D2.toInt(),
            0xFFE9E2BE.toInt(),
            0xFFC4D7CB.toInt(),
            0xFFEEF4E6.toInt(),
            0xFFD4DEC9.toInt()
        )
        val SILVER = intArrayOf(
            0xFFD5D9DE.toInt(),
            0xFFF6F8FA.toInt(),
            0xFFB9C6E8.toInt(),
            0xFFC9EBD6.toInt(),
            0xFFF1E3B4.toInt(),
            0xFFE9BFC9.toInt(),
            0xFFC9CDD3.toInt(),
            0xFFF6F8FA.toInt(),
            0xFFA9AEB6.toInt(),
            0xFFD5D9DE.toInt()
        )
    }
}
