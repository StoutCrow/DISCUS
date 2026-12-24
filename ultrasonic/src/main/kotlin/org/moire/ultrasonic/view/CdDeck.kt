/*
 * CdDeck.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.SweepGradient

/** A CD player with its lid open: the cover is printed on the disc. */
@SuppressLint("ViewConstructor")
@Suppress("MagicNumber") // a drawing
class CdDeck(context: Context) : DeckView(context, 290f, 250f) {
    override val coverPlace = RectF(X - PRINT_R, Y - PRINT_R, X + PRINT_R, Y + PRINT_R)

    private val body = fill(Color.BLACK).apply {
        shader = LinearGradient(
            0f,
            0f,
            0f,
            250f,
            0xFF44484E.toInt(),
            0xFF292C30.toInt(),
            Shader.TileMode.CLAMP
        )
    }
    private val edge = line(0xFF5B6067.toInt(), 1.5f)
    private val well = fill(0xFF17191B.toInt())
    private val button = fill(0xFF1F2226.toInt())
    private val lamp = fill(0xFF63C76A.toInt())
    private val silver = fill(Color.BLACK).apply {
        shader = RadialGradient(
            X,
            Y,
            DISC_R,
            intArrayOf(0xFFB9BEC5.toInt(), 0xFFDADDE1.toInt(), 0xFFC3C8CE.toInt()),
            floatArrayOf(0.6f, 0.85f, 1f),
            Shader.TileMode.CLAMP
        )
    }
    private val track = line(0x22000000, 0.6f)
    private val clear = fill(0xFFE6E9EC.toInt())
    private val ring = line(0xFFA9AEB5.toInt(), 1f)

    /** The colours stay under the lamp while the disc turns. */
    private val shine = fill(Color.WHITE).apply {
        val none = 0x00FFFFFF
        shader = SweepGradient(
            X,
            Y,
            intArrayOf(
                none,
                0x70AFA9EC,
                0x7085B7EB,
                0x709FE1CB,
                0x60FAC775,
                none,
                none,
                0x70F4C0D1,
                0x70FAC775,
                0x709FE1CB,
                0x6085B7EB,
                none,
                none
            ),
            floatArrayOf(
                0.02f,
                0.06f,
                0.09f,
                0.12f,
                0.15f,
                0.2f,
                0.5f,
                0.56f,
                0.59f,
                0.62f,
                0.65f,
                0.7f,
                1f
            )
        )
    }

    init {
        wholePart {
            drawRoundRect(1f, 1f, 289f, 249f, 28f, 28f, body)
            drawRoundRect(1f, 1f, 289f, 249f, 28f, 28f, edge)
            drawCircle(X, Y, DISC_R + 7, well)
            drawCircle(X, Y, DISC_R + 7, edge)
            drawRoundRect(12f, 224f, 44f, 236f, 6f, 6f, button)
            drawRoundRect(246f, 224f, 278f, 236f, 6f, 6f, button)
            drawCircle(270f, 22f, 3f, lamp)
        }
        turningPart(X, Y, DISC_R, TURN_MS) {
            drawCircle(X, Y, DISC_R, silver)
            for (r in 78..102 step 4) drawCircle(X, Y, r.toFloat(), track)
            drawCircle(X, Y, PRINT_R, coverPaint)
            drawCircle(X, Y, 25f, clear)
            drawCircle(X, Y, 25f, ring)
            drawCircle(X, Y, 18f, ring)
            drawCircle(X, Y, 10f, well)
        }
        part(RectF(X - DISC_R, Y - DISC_R, X + DISC_R, Y + DISC_R)) {
            drawCircle(X, Y, DISC_R, shine)
        }
    }

    private companion object {
        const val X = 145f
        const val Y = 125f
        const val DISC_R = 107f
        const val PRINT_R = 74f

        /** A real one turns several times a second: a blur, and too lively beside a road. */
        const val TURN_MS = 2_500L
    }
}
