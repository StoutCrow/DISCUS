/*
 * RoundedCoverView.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.content.Context
import android.graphics.Outline
import android.graphics.drawable.Drawable
import android.util.AttributeSet
import android.view.View
import android.view.ViewOutlineProvider
import androidx.appcompat.widget.AppCompatImageView
import kotlin.math.min

/** A whole cover with rounded corners, whatever its shape: wide ones are not cropped. */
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
                val radius = CORNER_DP * resources.displayMetrics.density
                outline.setRoundRect(left, top, left + w, top + h, radius)
            }
        }
    }

    override fun setImageDrawable(drawable: Drawable?) {
        super.setImageDrawable(drawable)
        invalidateOutline()
    }

    private companion object {
        const val CORNER_DP = 12
    }
}
