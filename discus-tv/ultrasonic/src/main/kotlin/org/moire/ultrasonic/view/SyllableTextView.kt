/*
 * SyllableTextView.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Shader
import android.text.Layout
import android.text.TextPaint
import android.util.AttributeSet
import androidx.appcompat.widget.AppCompatTextView
import androidx.core.graphics.ColorUtils
import androidx.core.graphics.withSave
import kotlin.math.PI
import kotlin.math.sin
import org.moire.ultrasonic.lyrics.Syllable
import org.moire.ultrasonic.lyrics.heldLetter

/**
 * A lyric line that can be drawn syllable by syllable: the colour sweeps through each one with
 * a soft edge while it rises a little, and a long held note swells and glows. Until [sing] is
 * called, and for right-to-left text, it is an ordinary TextView.
 */
class SyllableTextView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null,
    defStyleAttr: Int = 0
) : AppCompatTextView(context, attrs, defStyleAttr) {
    private var syllables: List<Syllable> = emptyList()
    private var positionMs = 0L
    private var accent = 0
    private val brush = TextPaint()
    private val base = TextPaint()
    private val density = resources.displayMetrics.density

    fun sing(syllables: List<Syllable>, positionMs: Long, accent: Int) {
        if (syllables === this.syllables && positionMs == this.positionMs &&
            accent == this.accent
        ) {
            return
        }
        this.syllables = syllables
        this.positionMs = positionMs
        this.accent = accent
        invalidate()
    }

    private var plain = 0
    private var blurred = 0

    /**
     * Lines further from the current one are blurrier: only the soft shadow of the text is
     * drawn. That works on every Android version and is drawn once, not on every frame.
     */
    fun blur(level: Int) {
        if (level == blurred) return
        if (blurred == 0) plain = currentTextColor
        blurred = level
        if (level == 0) {
            setShadowLayer(0f, 0f, 0f, 0)
            setTextColor(plain)
        } else {
            setShadowLayer(level * BLUR_DP * density, 0f, 0f, plain)
            setTextColor(Color.TRANSPARENT)
        }
    }

    /** A row that is used again starts sharp; its colour is set right after. */
    fun forgetBlur() {
        if (blurred != 0) setShadowLayer(0f, 0f, 0f, 0)
        blurred = 0
    }

    fun stopSinging() {
        if (syllables.isEmpty()) return
        syllables = emptyList()
        invalidate()
    }

    /** Smoothly lifts and scales the active lyric line in Complex mode. */
    fun setActiveLift(active: Boolean, animate: Boolean = true) {
        val targetScale = if (active) ACTIVE_SCALE else 1f
        val targetLift = if (active) -ACTIVE_LIFT_DP * density else 0f
        if (!animate) {
            this.animate().cancel()
            scaleX = targetScale
            scaleY = targetScale
            translationY = targetLift
            return
        }
        if (scaleX == targetScale && translationY == targetLift) return
        pivotX = 0f
        pivotY = height / 2f
        this.animate()
            .scaleX(targetScale)
            .scaleY(targetScale)
            .translationY(targetLift)
            .setDuration(LIFT_MS)
            .start()
    }

    override fun onDraw(canvas: Canvas) {
        val lines = layout
        val fits = syllables.isNotEmpty() && syllables.last().end <= text.length
        if (lines == null || !fits || hasRtl(lines)) {
            super.onDraw(canvas)
            return
        }
        brush.set(paint)
        base.set(paint)
        canvas.withSave {
            translate(totalPaddingLeft.toFloat(), totalPaddingTop.toFloat())
            syllables.forEach { drawSyllable(this, lines, it) }
        }
    }

    private fun hasRtl(lines: Layout) = (0 until lines.lineCount).any {
        lines.getParagraphDirection(it) == Layout.DIR_RIGHT_TO_LEFT
    } || syllables.any { lines.isRtlCharAt(it.start) }

    /** A syllable that wraps is drawn in one part for each visual line. */
    private fun drawSyllable(canvas: Canvas, lines: Layout, syllable: Syllable) {
        val length = syllable.end - syllable.start
        val sung = syllable.progress(positionMs) * length
        for (row in lines.getLineForOffset(
            syllable.start
        )..lines.getLineForOffset(syllable.end - 1)) {
            val from = maxOf(syllable.start, lines.getLineStart(row))
            val lineEnd = lines.getLineVisibleEnd(row)
            val to = minOf(syllable.end, lineEnd)
            if (to <= from) continue
            val left = lines.getPrimaryHorizontal(from)
            val right =
                if (to == lineEnd) lines.getLineRight(row) else lines.getPrimaryHorizontal(to)
            val part = ((sung - (from - syllable.start)) / (to - from)).coerceIn(0f, 1f)
            val baseline = lines.getLineBaseline(row).toFloat()
            val held = syllable.isLong && part > 0f && part < 1f
            if (held && standsAlone(from, to)) {
                drawHeld(canvas, lines, from, to, baseline, part)
            } else {
                drawPart(canvas, from, to, left, right, baseline, part, syllable.isLong)
            }
        }
    }

    /** Letters that keep their shape when drawn one by one, and few enough to do so. */
    private fun standsAlone(from: Int, to: Int) = to - from <= MOST_LETTERS &&
        (from until to).all {
            text[it] < JOINING_FROM || text[it] in GREEK_CYRILLIC ||
                text[it] in EAST_ASIAN
        }

    /** A held note: its letters rise one after the other and stay up until it ends. */
    @Suppress("LongParameterList") // plain numbers, so that a frame creates no extra objects
    private fun drawHeld(
        canvas: Canvas,
        lines: Layout,
        from: Int,
        to: Int,
        baseline: Float,
        progress: Float
    ) {
        val count = text.substring(from, to).trimEnd().length
        base.color = currentTextColor
        for (i in 0 until count) {
            val at = from + i
            val left = lines.getPrimaryHorizontal(at)
            val width = paint.measureText(text, at, at + 1)
            val sung = (progress * count - i).coerceIn(0f, 1f)
            val raised = heldLetter(i, count, progress)
            if (raised > 0f) {
                val alpha = (LONG_GLOW_ALPHA * raised).toInt()
                val glow = ColorUtils.setAlphaComponent(accent, alpha)
                brush.setShadowLayer(LONG_GLOW_DP * density, 0f, 0f, glow)
            } else {
                brush.clearShadowLayer()
            }
            canvas.withSave {
                translate(0f, -density * (RISE_DP * sung + LETTER_RISE_DP * raised))
                val stretch = 1f + LETTER_STRETCH * raised
                scale(stretch, stretch, left + width / 2, baseline)
                if (sung < 1f) drawText(text, at, at + 1, left, baseline, base)
                colour(left, left + width, sung)
                if (sung > 0f) drawText(text, at, at + 1, left, baseline, brush)
            }
        }
    }

    @Suppress("LongParameterList") // plain numbers, so that a frame creates no extra objects
    private fun drawPart(
        canvas: Canvas,
        from: Int,
        to: Int,
        left: Float,
        right: Float,
        baseline: Float,
        progress: Float,
        long: Boolean
    ) {
        // 0 at both ends of the note, 1 in the middle.
        val sweeping = progress > 0f && progress < 1f
        val swell = if (sweeping) sin(progress * PI).toFloat() else 0f
        when {
            swell > 0f -> {
                val radius = (if (long) LONG_GLOW_DP else GLOW_DP) * density
                val alpha = ((if (long) LONG_GLOW_ALPHA else GLOW_ALPHA) * swell).toInt()
                brush.setShadowLayer(radius, 0f, 0f, ColorUtils.setAlphaComponent(accent, alpha))
            }

            progress >= 1f -> {
                brush.setShadowLayer(
                    REST_GLOW_DP * density,
                    0f,
                    0f,
                    ColorUtils.setAlphaComponent(accent, REST_GLOW_ALPHA)
                )
            }

            else -> brush.clearShadowLayer()
        }
        canvas.withSave {
            // Sung text stays raised until the line is over.
            translate(0f, -RISE_DP * density * progress * (2 - progress))
            if (long && swell > 0f) {
                val stretch = 1f + STRETCH * swell
                scale(stretch, stretch, (left + right) / 2, baseline)
            }
            if (sweeping) {
                // The rest of the word stays plain below, so only what is sung glows.
                base.color = currentTextColor
                drawText(text, from, to, left, baseline, base)
            }
            colour(left, right, progress)
            drawText(text, from, to, left, baseline, brush)
        }
    }

    private fun colour(left: Float, right: Float, progress: Float) {
        brush.shader = null
        when {
            progress <= 0f -> brush.color = currentTextColor

            progress >= 1f -> brush.color = accent

            else -> {
                val feather = textSize * FEATHER
                val edge = left + (right - left + feather) * progress
                // The gradient is dimmed by the brush's own colour, which can be see-through.
                brush.color = accent
                brush.shader = LinearGradient(
                    edge - feather,
                    0f,
                    edge,
                    0f,
                    accent,
                    ColorUtils.setAlphaComponent(accent, 0),
                    Shader.TileMode.CLAMP
                )
            }
        }
    }

    private companion object {
        /** Width of the soft edge of the sweep, in text sizes. */
        const val FEATHER = 0.45f
        const val BLUR_DP = 1.3f
        const val RISE_DP = 2f
        const val ACTIVE_SCALE = 1.04f
        const val ACTIVE_LIFT_DP = 2f
        const val LIFT_MS = 180L
        const val STRETCH = 0.09f
        const val GLOW_DP = 5.5f
        const val GLOW_ALPHA = 0x80
        const val REST_GLOW_DP = 3.5f
        const val REST_GLOW_ALPHA = 0x48
        const val LETTER_RISE_DP = 5f
        const val LETTER_STRETCH = 0.1f
        const val MOST_LETTERS = 14

        // Accents of their own and scripts whose letters join start here.
        const val JOINING_FROM = '\u0300'
        val GREEK_CYRILLIC = '\u0370'..'\u0482'
        val EAST_ASIAN = '\u3040'..'\uD7A3'
        const val LONG_GLOW_DP = 10f
        const val LONG_GLOW_ALPHA = 0xD0
    }
}
