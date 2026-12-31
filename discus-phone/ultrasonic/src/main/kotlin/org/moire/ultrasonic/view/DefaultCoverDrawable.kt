/*
 * DefaultCoverDrawable.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.graphics.Canvas
import android.graphics.ColorFilter
import android.graphics.Paint
import android.graphics.PixelFormat
import android.graphics.RectF
import android.graphics.drawable.Drawable
import java.util.Locale
import kotlin.math.min

/**
 * Deterministic physical-media fallback artwork ([MediaKind.VINYL], [MediaKind.CD], or
 * [MediaKind.CASSETTE]) derived from a track or album's metadata using an FNV-1a 32-bit hash.
 */
class DefaultCoverDrawable(
    val spec: Spec,
) : Drawable() {

    enum class MediaKind {
        VINYL,
        CD,
        CASSETTE,
    }

    data class CoverPalette(
        val background: Int,
        val accent: Int,
        val secondary: Int,
    )

    data class Spec(
        val kind: MediaKind,
        val palette: CoverPalette,
        val key: String,
        val hash: Int,
    )

    private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.FILL
    }
    private val strokePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
    }
    private val rect = RectF()

    override fun getIntrinsicWidth(): Int = INTRINSIC_SIZE_PX

    override fun getIntrinsicHeight(): Int = INTRINSIC_SIZE_PX

    override fun draw(canvas: Canvas) {
        val w = bounds.width().toFloat()
        val h = bounds.height().toFloat()
        if (w <= 0f || h <= 0f) return

        val left = bounds.left.toFloat()
        val top = bounds.top.toFloat()
        val cx = left + w / 2f
        val cy = top + h / 2f
        val size = min(w, h)

        fillPaint.color = spec.palette.background
        canvas.drawRect(left, top, left + w, top + h, fillPaint)

        when (spec.kind) {
            MediaKind.VINYL -> drawVinyl(canvas, cx, cy, size)
            MediaKind.CD -> drawCd(canvas, cx, cy, size)
            MediaKind.CASSETTE -> drawCassette(canvas, cx, cy, size)
        }
    }

    private fun drawVinyl(canvas: Canvas, cx: Float, cy: Float, size: Float) {
        val outerRadius = size * VINYL_OUTER_RATIO
        fillPaint.color = VINYL_DISC_COLOR
        canvas.drawCircle(cx, cy, outerRadius, fillPaint)

        strokePaint.color = VINYL_RIM_COLOR
        strokePaint.strokeWidth = size * THIN_STROKE_RATIO
        canvas.drawCircle(cx, cy, outerRadius - strokePaint.strokeWidth / 2f, strokePaint)

        strokePaint.color = VINYL_GROOVE_COLOR
        for (ratio in VINYL_GROOVE_RATIOS) {
            canvas.drawCircle(cx, cy, size * ratio, strokePaint)
        }

        val labelRadius = size * VINYL_LABEL_RATIO
        fillPaint.color = spec.palette.accent
        canvas.drawCircle(cx, cy, labelRadius, fillPaint)

        strokePaint.color = spec.palette.secondary
        strokePaint.strokeWidth = size * LABEL_RING_STROKE_RATIO
        canvas.drawCircle(cx, cy, size * VINYL_INNER_RING_RATIO, strokePaint)

        fillPaint.color = spec.palette.background
        canvas.drawCircle(cx, cy, size * VINYL_SPINDLE_RATIO, fillPaint)
    }

    private fun drawCd(canvas: Canvas, cx: Float, cy: Float, size: Float) {
        val outerRadius = size * CD_OUTER_RATIO
        fillPaint.color = CD_DISC_COLOR
        canvas.drawCircle(cx, cy, outerRadius, fillPaint)

        rect.set(cx - outerRadius, cy - outerRadius, cx + outerRadius, cy + outerRadius)
        fillPaint.color = withAlpha(spec.palette.accent, CD_PRISM_ALPHA)
        canvas.drawArc(rect, CD_ARC_ONE_START, CD_ARC_SWEEP, true, fillPaint)
        canvas.drawArc(
            rect,
            CD_ARC_ONE_START + HALF_TURN_DEG,
            CD_ARC_SWEEP,
            true,
            fillPaint,
        )

        fillPaint.color = withAlpha(spec.palette.secondary, CD_PRISM_SECONDARY_ALPHA)
        canvas.drawArc(rect, CD_ARC_TWO_START, CD_ARC_SECONDARY_SWEEP, true, fillPaint)
        canvas.drawArc(
            rect,
            CD_ARC_TWO_START + HALF_TURN_DEG,
            CD_ARC_SECONDARY_SWEEP,
            true,
            fillPaint,
        )

        strokePaint.color = CD_RIM_COLOR
        strokePaint.strokeWidth = size * THIN_STROKE_RATIO
        canvas.drawCircle(cx, cy, outerRadius - strokePaint.strokeWidth / 2f, strokePaint)

        fillPaint.color = CD_CLAMP_COLOR
        canvas.drawCircle(cx, cy, size * CD_CLAMP_RATIO, fillPaint)

        strokePaint.color = CD_CLAMP_RING_COLOR
        canvas.drawCircle(cx, cy, size * CD_CLAMP_INNER_RATIO, strokePaint)

        fillPaint.color = spec.palette.background
        canvas.drawCircle(cx, cy, size * CD_SPINDLE_RATIO, fillPaint)
    }

    private fun drawCassette(canvas: Canvas, cx: Float, cy: Float, size: Float) {
        val shellW = size * CASSETTE_WIDTH_RATIO
        val shellH = size * CASSETTE_HEIGHT_RATIO
        val corner = size * CASSETTE_CORNER_RATIO
        val left = cx - shellW / 2f
        val top = cy - shellH / 2f

        rect.set(left, top, left + shellW, top + shellH)
        fillPaint.color = CASSETTE_SHELL_COLOR
        canvas.drawRoundRect(rect, corner, corner, fillPaint)

        strokePaint.color = CASSETTE_BORDER_COLOR
        strokePaint.strokeWidth = size * THIN_STROKE_RATIO
        canvas.drawRoundRect(rect, corner, corner, strokePaint)

        val labelPadX = shellW * CASSETTE_LABEL_PAD_X_RATIO
        val labelTop = top + shellH * CASSETTE_LABEL_TOP_RATIO
        val labelH = shellH * CASSETTE_LABEL_HEIGHT_RATIO
        val labelCorner = corner * CASSETTE_INNER_CORNER_SCALE
        rect.set(left + labelPadX, labelTop, left + shellW - labelPadX, labelTop + labelH)
        fillPaint.color = CASSETTE_CREAM_LABEL_COLOR
        canvas.drawRoundRect(rect, labelCorner, labelCorner, fillPaint)

        val stripeH = labelH * CASSETTE_STRIPE_HEIGHT_RATIO
        rect.set(left + labelPadX, labelTop, left + shellW - labelPadX, labelTop + stripeH)
        fillPaint.color = spec.palette.accent
        canvas.drawRoundRect(rect, labelCorner, labelCorner, fillPaint)

        val ruleY = labelTop + stripeH + labelH * CASSETTE_RULE_OFFSET_RATIO
        strokePaint.color = spec.palette.secondary
        strokePaint.strokeWidth = size * THIN_STROKE_RATIO
        canvas.drawLine(
            left + labelPadX + corner,
            ruleY,
            left + shellW - labelPadX - corner,
            ruleY,
            strokePaint,
        )

        val windowW = shellW * CASSETTE_WINDOW_WIDTH_RATIO
        val windowH = shellH * CASSETTE_WINDOW_HEIGHT_RATIO
        val windowTop = cy - windowH * CASSETTE_WINDOW_OFFSET_RATIO
        rect.set(cx - windowW / 2f, windowTop, cx + windowW / 2f, windowTop + windowH)
        fillPaint.color = CASSETTE_WINDOW_COLOR
        canvas.drawRoundRect(rect, labelCorner, labelCorner, fillPaint)

        val spoolY = windowTop + windowH / 2f
        val spoolOffset = windowW * CASSETTE_SPOOL_OFFSET_RATIO
        drawSpool(canvas, cx - spoolOffset, spoolY, size)
        drawSpool(canvas, cx + spoolOffset, spoolY, size)
    }

    private fun drawSpool(canvas: Canvas, x: Float, y: Float, size: Float) {
        fillPaint.color = CASSETTE_TAPE_REEL_COLOR
        canvas.drawCircle(x, y, size * CASSETTE_REEL_RATIO, fillPaint)

        fillPaint.color = CASSETTE_SPOOL_HUB_COLOR
        canvas.drawCircle(x, y, size * CASSETTE_HUB_RATIO, fillPaint)

        fillPaint.color = CASSETTE_WINDOW_COLOR
        canvas.drawCircle(x, y, size * CASSETTE_HUB_HOLE_RATIO, fillPaint)
    }

    override fun setAlpha(alpha: Int) {
        fillPaint.alpha = alpha
        strokePaint.alpha = alpha
        invalidateSelf()
    }

    override fun setColorFilter(colorFilter: ColorFilter?) {
        fillPaint.colorFilter = colorFilter
        strokePaint.colorFilter = colorFilter
        invalidateSelf()
    }

    @Deprecated("Deprecated in Java")
    override fun getOpacity(): Int = PixelFormat.TRANSLUCENT

    companion object {
        const val INTRINSIC_SIZE_PX = 512

        private const val FNV_OFFSET_BASIS = 0x811c9dc5.toInt()
        private const val FNV_PRIME = 0x01000193
        private const val BYTE_MASK = 0xFF
        private const val ALPHA_SHIFT = 24
        private const val RGB_MASK = 0x00FFFFFF

        private const val THIN_STROKE_RATIO = 0.008f
        private const val LABEL_RING_STROKE_RATIO = 0.012f
        private const val HALF_TURN_DEG = 180f

        private const val VINYL_OUTER_RATIO = 0.42f
        private const val VINYL_LABEL_RATIO = 0.165f
        private const val VINYL_INNER_RING_RATIO = 0.125f
        private const val VINYL_SPINDLE_RATIO = 0.036f
        private const val VINYL_DISC_COLOR = 0xFF14151A.toInt()
        private const val VINYL_RIM_COLOR = 0x33FFFFFF
        private const val VINYL_GROOVE_COLOR = 0x1EFFFFFF
        private val VINYL_GROOVE_RATIOS = floatArrayOf(0.37f, 0.31f, 0.25f)

        private const val CD_OUTER_RATIO = 0.42f
        private const val CD_CLAMP_RATIO = 0.145f
        private const val CD_CLAMP_INNER_RATIO = 0.105f
        private const val CD_SPINDLE_RATIO = 0.062f
        private const val CD_DISC_COLOR = 0xFFD5DCE4.toInt()
        private const val CD_RIM_COLOR = 0x88FFFFFF.toInt()
        private const val CD_CLAMP_COLOR = 0x66FFFFFF
        private const val CD_CLAMP_RING_COLOR = 0x44000000
        private const val CD_PRISM_ALPHA = 0x55
        private const val CD_PRISM_SECONDARY_ALPHA = 0x38
        private const val CD_ARC_ONE_START = -38f
        private const val CD_ARC_SWEEP = 42f
        private const val CD_ARC_TWO_START = 18f
        private const val CD_ARC_SECONDARY_SWEEP = 28f

        private const val CASSETTE_WIDTH_RATIO = 0.78f
        private const val CASSETTE_HEIGHT_RATIO = 0.50f
        private const val CASSETTE_CORNER_RATIO = 0.045f
        private const val CASSETTE_INNER_CORNER_SCALE = 0.5f
        private const val CASSETTE_LABEL_PAD_X_RATIO = 0.08f
        private const val CASSETTE_LABEL_TOP_RATIO = 0.12f
        private const val CASSETTE_LABEL_HEIGHT_RATIO = 0.58f
        private const val CASSETTE_STRIPE_HEIGHT_RATIO = 0.26f
        private const val CASSETTE_RULE_OFFSET_RATIO = 0.14f
        private const val CASSETTE_WINDOW_WIDTH_RATIO = 0.54f
        private const val CASSETTE_WINDOW_HEIGHT_RATIO = 0.22f
        private const val CASSETTE_WINDOW_OFFSET_RATIO = 0.35f
        private const val CASSETTE_SPOOL_OFFSET_RATIO = 0.28f
        private const val CASSETTE_REEL_RATIO = 0.052f
        private const val CASSETTE_HUB_RATIO = 0.032f
        private const val CASSETTE_HUB_HOLE_RATIO = 0.015f
        private const val CASSETTE_SHELL_COLOR = 0xFF23252C.toInt()
        private const val CASSETTE_BORDER_COLOR = 0x33FFFFFF
        private const val CASSETTE_CREAM_LABEL_COLOR = 0xFFF2EAD8.toInt()
        private const val CASSETTE_WINDOW_COLOR = 0xFF13151A.toInt()
        private const val CASSETTE_TAPE_REEL_COLOR = 0xFF3E352E.toInt()
        private const val CASSETTE_SPOOL_HUB_COLOR = 0xFFDADCE0.toInt()

        val PALETTES: List<CoverPalette> = listOf(
            CoverPalette(
                background = 0xFF24171A.toInt(),
                accent = 0xFFD1495B.toInt(),
                secondary = 0xFFF4B942.toInt(),
            ),
            CoverPalette(
                background = 0xFF161F2E.toInt(),
                accent = 0xFF3A86FF.toInt(),
                secondary = 0xFFA2D2FF.toInt(),
            ),
            CoverPalette(
                background = 0xFF15241D.toInt(),
                accent = 0xFF2A9D8F.toInt(),
                secondary = 0xFFE9C46A.toInt(),
            ),
            CoverPalette(
                background = 0xFF271F14.toInt(),
                accent = 0xFFE07A5F.toInt(),
                secondary = 0xFFF2CC8F.toInt(),
            ),
            CoverPalette(
                background = 0xFF21182B.toInt(),
                accent = 0xFF9B5DE5.toInt(),
                secondary = 0xFFF15BB5.toInt(),
            ),
            CoverPalette(
                background = 0xFF281914.toInt(),
                accent = 0xFFC8553D.toInt(),
                secondary = 0xFFFFD5C2.toInt(),
            ),
            CoverPalette(
                background = 0xFF162326.toInt(),
                accent = 0xFF4EA8DE.toInt(),
                secondary = 0xFF80FFDB.toInt(),
            ),
            CoverPalette(
                background = 0xFF221D23.toInt(),
                accent = 0xFFE56B6F.toInt(),
                secondary = 0xFFEACDC2.toInt(),
            ),
        )

        /** Creates a deterministic [DefaultCoverDrawable] for the given metadata. */
        fun forTrack(
            album: String?,
            artist: String?,
            title: String? = null,
        ): DefaultCoverDrawable = DefaultCoverDrawable(resolveSpec(album, artist, title))

        /** Computes the deterministic [Spec] for [album], [artist], and [title]. */
        fun resolveSpec(
            album: String?,
            artist: String?,
            title: String? = null,
        ): Spec {
            val key = buildNormalizedKey(album, artist, title)
            val hash = fnv1a32(key)
            val unsigned = hash.toUInt()
            val kinds = MediaKind.entries
            val kind = kinds[(unsigned % kinds.size.toUInt()).toInt()]
            val palette = PALETTES[((unsigned / kinds.size.toUInt()) % PALETTES.size.toUInt()).toInt()]
            return Spec(kind = kind, palette = palette, key = key, hash = hash)
        }

        internal fun buildNormalizedKey(
            album: String?,
            artist: String?,
            title: String? = null,
        ): String {
            val primary = album?.takeIf { it.isNotBlank() } ?: title
            return "${normalize(primary)}|${normalize(artist)}"
        }

        internal fun fnv1a32(input: String): Int {
            var hash = FNV_OFFSET_BASIS
            for (byte in input.toByteArray(Charsets.UTF_8)) {
                hash = hash xor (byte.toInt() and BYTE_MASK)
                hash *= FNV_PRIME
            }
            return hash
        }

        private fun normalize(value: String?): String =
            value?.trim()?.lowercase(Locale.ROOT).orEmpty()

        private fun withAlpha(color: Int, alpha: Int): Int =
            (alpha shl ALPHA_SHIFT) or (color and RGB_MASK)
    }
}
