/*
 * CoverView.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.content.Context
import android.graphics.Outline
import android.util.AttributeSet
import android.view.View
import android.view.ViewOutlineProvider
import androidx.appcompat.widget.AppCompatImageView
import kotlin.math.min
import org.moire.ultrasonic.R

/**
 * A picture with rounded corners, or a round one when [corner] is half its size or more. The
 * outline does the clipping: Material's ShapeableImageView draws every picture through a layer of
 * its own, which a screen full of them can't afford on a slow phone.
 */
class CoverView(context: Context, attrs: AttributeSet?) : AppCompatImageView(context, attrs) {
    var corner = 0f
        set(value) {
            field = value
            invalidateOutline()
        }

    init {
        val values = context.obtainStyledAttributes(attrs, R.styleable.CoverView)
        corner = values.getDimension(R.styleable.CoverView_corner, 0f)
        values.recycle()
        clipToOutline = true
        outlineProvider = object : ViewOutlineProvider() {
            override fun getOutline(view: View, outline: Outline) =
                outline.setRoundRect(0, 0, width, height, min(corner, min(width, height) / 2f))
        }
    }
}
