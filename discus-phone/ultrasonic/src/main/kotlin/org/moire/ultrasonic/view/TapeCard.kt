/*
 * TapeCard.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.text.StaticLayout
import android.text.TextPaint
import android.text.TextUtils
import androidx.core.graphics.ColorUtils
import androidx.core.graphics.withTranslation

/** The cover of a mixtape that has no picture: its [colour] with its [name], [size] wide. */
@Suppress("MagicNumber") // a drawing
fun tapeCard(name: String, colour: Int, size: Int): Bitmap {
    val back = ColorUtils.setAlphaComponent(colour, 0xFF)
    val card = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
    val canvas = Canvas(card)
    canvas.drawColor(back)
    val edge = size / 10f
    val text = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
        color = if (ColorUtils.calculateLuminance(back) > 0.4) Color.BLACK else Color.WHITE
        textSize = size / 7f
        typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    }
    val lines = StaticLayout.Builder
        .obtain(name, 0, name.length, text, (size - 2 * edge).toInt().coerceAtLeast(1))
        .setMaxLines(4)
        .setEllipsize(TextUtils.TruncateAt.END)
        .build()
    canvas.withTranslation(edge, size - edge - lines.height) { lines.draw(this) }
    return card
}
