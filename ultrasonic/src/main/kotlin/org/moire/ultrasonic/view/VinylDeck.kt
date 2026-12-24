/*
 * VinylDeck.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.PointF
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.SweepGradient
import kotlin.math.abs
import kotlin.math.acos
import kotlin.math.atan2
import kotlin.math.hypot

/** A record player: the cover is the record's label, and the needle crosses it with the song. */
@SuppressLint("ViewConstructor")
@Suppress("MagicNumber") // a drawing
class VinylDeck(context: Context) : DeckView(context, 290f, 250f) {
    override val coverPlace = RectF(X - LABEL_R, Y - LABEL_R, X + LABEL_R, Y + LABEL_R)

    private val wood = fill(Color.BLACK).apply {
        shader = LinearGradient(
            0f,
            0f,
            290f,
            250f,
            intArrayOf(0xFF5E4330.toInt(), 0xFF473122.toInt(), 0xFF543B29.toInt()),
            null,
            Shader.TileMode.CLAMP
        )
    }
    private val grain = line(0x18000000, 1.2f)
    private val platter = fill(0xFF2C2C2C.toInt())
    private val rim = line(0xFF6E6E6E.toInt(), 1.5f)
    private val black = fill(0xFF0C0C0C.toInt())
    private val groove = line(0xFF222222.toInt(), 0.7f)
    private val gap = line(0xFF050505.toInt(), 1.6f)
    private val pin = fill(0xFFD8D8D8.toInt())
    private val steel = line(0xFFC9C9C9.toInt(), 5f)
    private val shade = line(0x50000000, 6f)
    private val head = fill(0xFFE8E8E8.toInt())
    private val base = fill(0xFF8A8A8A.toInt())
    private val lamp = fill(0xFFEF9F27.toInt())

    /** The light stays where it is while the record turns under it. */
    private val light = fill(Color.WHITE).apply {
        val clear = Color.TRANSPARENT
        val white = 0x2EFFFFFF
        shader = SweepGradient(
            X,
            Y,
            intArrayOf(clear, clear, white, clear, clear, white, clear, clear),
            floatArrayOf(0f, 0.08f, 0.13f, 0.18f, 0.58f, 0.63f, 0.68f, 1f)
        )
    }

    init {
        wholePart {
            drawRoundRect(0f, 0f, 290f, 250f, 12f, 12f, wood)
            for (i in 1..12) drawLine(6f, i * 19f, 284f, i * 19f + if (i % 2 == 0) 3 else -4, grain)
            drawCircle(X, Y, 113f, platter)
            drawCircle(X, Y, 113f, rim)
            drawCircle(PIVOT.x, 222f, 7f, platter)
            drawCircle(PIVOT.x, 222f, 3f, lamp)
        }
        turningPart(X, Y, RECORD_R, TURN_MS) {
            drawCircle(X, Y, RECORD_R, black)
            var r = RECORD_R - 5
            while (r > LABEL_R + 4) {
                drawCircle(X, Y, r, groove)
                r -= 2.4f
            }
            listOf(86f, 72f, 60f).forEach { drawCircle(X, Y, it, gap) }
            drawCircle(X, Y, LABEL_R, coverPaint)
        }
        part(RectF(X - RECORD_R, Y - RECORD_R, X + RECORD_R, Y + RECORD_R)) {
            drawCircle(X, Y, RECORD_R - 1, light)
            drawCircle(X, Y, 4f, pin)
        }
    }

    private val arm = part(RectF(236f, 0f, 278f, 215f), PIVOT) {
        drawLine(PIVOT.x + 4, 20f, PIVOT.x + 4, 184f, shade)
        drawLine(PIVOT.x, 12f, PIVOT.x, 184f, steel)
        drawRoundRect(PIVOT.x - 9, 4f, PIVOT.x + 9, 22f, 3f, 3f, base)
        drawRoundRect(PIVOT.x - 8, 178f, PIVOT.x + 8, 206f, 3f, 3f, head)
        drawCircle(PIVOT.x, PIVOT.y, 17f, base)
        drawCircle(PIVOT.x, PIVOT.y, 8f, pin)
    }

    override fun onProgress(part: Float?) {
        val angle = part?.let(::needleAngle) ?: 0f
        if (abs(arm.rotation - angle) < JUMP) {
            arm.animate().cancel()
            arm.rotation = angle
        } else {
            arm.animate().rotation(angle).setDuration(MOVE_MS).start()
        }
    }

    companion object {
        private const val X = 125f
        private const val Y = 125f
        private const val RECORD_R = 107f
        private const val LABEL_R = 42f
        private const val TURN_MS = 4_000L
        private const val JUMP = 1f
        private const val MOVE_MS = 700L
        private val PIVOT = PointF(257f, 37f)
        private const val ARM = 160f
        private const val FIRST_GROOVE = 99f
        private const val LAST_GROOVE = 50f

        /** The arm's turn, from hanging straight down, that puts the needle on the song's place. */
        internal fun needleAngle(part: Float): Float {
            val groove = FIRST_GROOVE + (LAST_GROOVE - FIRST_GROOVE) * part
            val away = hypot(PIVOT.x - X, Y - PIVOT.y)
            val middle = atan2(PIVOT.x - X, Y - PIVOT.y)
            val between = (ARM * ARM + away * away - groove * groove) / (2 * ARM * away)
            return Math.toDegrees((middle - acos(between)).toDouble()).toFloat()
        }
    }
}
