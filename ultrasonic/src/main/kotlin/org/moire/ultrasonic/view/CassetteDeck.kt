/*
 * CassetteDeck.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import android.text.TextPaint
import android.text.TextUtils
import androidx.core.graphics.withClip
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.sin
import kotlin.math.sqrt

/** A cassette: the song is written on it, and the tape winds from one reel to the other. */
@SuppressLint("ViewConstructor")
@Suppress("MagicNumber") // a drawing
class CassetteDeck(context: Context) : DeckView(context, 290f, 200f) {
    override val coverPlace = RectF(16f, 16f, 274f, 144f)

    private val shell = fill(Color.BLACK).apply {
        shader = LinearGradient(
            0f,
            0f,
            0f,
            200f,
            0xFFE2DDD1.toInt(),
            0xFFCBC5B6.toInt(),
            Shader.TileMode.CLAMP
        )
    }
    private val seam = line(0xFFB4AE9E.toInt(), 1.5f)
    private val screw = fill(0xFF9C9687.toInt())
    private val slot = line(0xFF5C584E.toInt(), 1.4f)
    private val paper = fill(0xFFF7F4EA.toInt())
    private val rule = line(0x55B5623A, 1f)
    private val dark = fill(0xFF1C1A18.toInt())
    private val frame = line(0x66FFFFFF, 1.5f)
    private val foot = fill(0xFFBDB7A7.toInt())
    private val brown = fill(0xFF5A3A26.toInt())
    private val winding = line(0xFF6B4830.toInt(), 0.8f)
    private val hub = fill(0xFFF7F4EA.toInt())
    private val tooth = line(0xFF1C1A18.toInt(), 4f)
    private val ink = TextPaint(TextPaint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF222222.toInt()
        textSize = 16f
        typeface = Typeface.create("casual", Typeface.NORMAL)
    }
    private val window = Path().apply {
        addRoundRect(WINDOW, 34f, 34f, Path.Direction.CW)
    }
    private val trapezoid = Path().apply {
        moveTo(60f, 199f)
        lineTo(74f, 158f)
        lineTo(216f, 158f)
        lineTo(230f, 199f)
        close()
    }
    private var wound = 0f

    init {
        wholePart {
            drawRoundRect(1f, 1f, 289f, 199f, 12f, 12f, shell)
            drawRoundRect(1f, 1f, 289f, 199f, 12f, 12f, seam)
            for (x in listOf(10f, 280f)) {
                for (y in listOf(10f, 190f)) {
                    drawCircle(x, y, 4.5f, screw)
                    drawLine(x - 2.5f, y - 1.5f, x + 2.5f, y + 1.5f, slot)
                }
            }
            drawPath(trapezoid, foot)
            drawPath(trapezoid, seam)
            for (x in listOf(100f, 190f)) drawCircle(x, 182f, 6f, dark)
            for (x in listOf(124f, 166f)) drawRect(x - 3, 179f, x + 3, 185f, dark)
            drawRoundRect(coverPlace, 6f, 6f, coverPaint)
            drawRoundRect(26f, 23f, 264f, 55f, 3f, 3f, paper)
            drawLine(34f, 49f, 256f, 49f, rule)
            val text = TextUtils.ellipsize(title, ink, 218f, TextUtils.TruncateAt.END)
            drawText(text.toString(), 36f, 44f, ink)
        }
    }

    private val tape = part(WINDOW) {
        drawPath(window, dark)
        withClip(window) {
            val (left, right) = packs(wound)
            pack(LEFT, left)
            pack(RIGHT, right)
        }
        drawPath(window, frame)
    }

    init {
        // While it plays, both reels turn against the clock.
        listOf(LEFT, RIGHT).forEach { x ->
            turningPart(x, Y, HUB_R, -TURN_MS) {
                drawCircle(x, Y, HUB_R, hub)
                for (i in 0 until TEETH) {
                    val at = 2 * PI * i / TEETH
                    val dx = cos(at).toFloat()
                    val dy = sin(at).toFloat()
                    drawLine(x + dx * 10, Y + dy * 10, x + dx * 15, Y + dy * 15, tooth)
                }
                drawCircle(x, Y, 8f, dark)
            }
        }
    }

    private fun android.graphics.Canvas.pack(x: Float, radius: Float) {
        drawCircle(x, Y, radius, brown)
        var r = radius - 3
        while (r > HUB_R) {
            drawCircle(x, Y, r, winding)
            r -= 4
        }
    }

    override fun onProgress(part: Float?) {
        val now = part ?: 0f
        if (abs(now - wound) < STEP && part != null) return
        wound = now
        tape.invalidate()
    }

    companion object {
        private const val LEFT = 90f
        private const val RIGHT = 200f
        private const val Y = 98f
        private const val HUB_R = 18f
        private const val FULL = 46f
        private const val EMPTY = 20f
        private const val TEETH = 6
        private const val TURN_MS = 5_000L
        private const val STEP = 0.002f
        private val WINDOW = RectF(46f, 64f, 244f, 132f)

        /** How thick the tape lies on both reels: what leaves one is on the other. */
        internal fun packs(part: Float): Pair<Float, Float> {
            val full = FULL * FULL
            val moved = (full - EMPTY * EMPTY) * part
            return sqrt(full - moved) to sqrt(EMPTY * EMPTY + moved)
        }
    }
}
