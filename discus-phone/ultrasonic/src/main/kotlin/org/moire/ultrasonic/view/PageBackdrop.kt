/*
 * PageBackdrop.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.animation.ArgbEvaluator
import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.util.AttributeSet
import android.view.View
import androidx.core.graphics.ColorUtils
import org.moire.ultrasonic.util.PowerProfiles

/**
 * The colour at the top of a Library page, behind the status bar and the toolbar too. There is
 * one for the whole window; a page colours it and moves it along while its list scrolls.
 */
class PageBackdrop(context: Context, attrs: AttributeSet?) : View(context, attrs) {
    private val gradient = GradientDrawable().apply {
        orientation = GradientDrawable.Orientation.TOP_BOTTOM
    }
    private var shown = Color.TRANSPARENT
    private var animator: ValueAnimator? = null
    private var scrolled = 0

    /** The status bar's height: the view starts that much above the content. */
    var inset = 0
        set(value) {
            field = value
            place()
        }

    init {
        background = gradient
        paint(shown)
    }

    // With Android's animations off, the animator jumps to its end by itself.
    fun fadeTo(colour: Int) {
        animator?.cancel()
        if (!PowerProfiles.ui().fades) {
            paint(colour)
            return
        }
        animator = ValueAnimator.ofObject(ArgbEvaluator(), shown, colour).apply {
            duration = FADE_MS
            addUpdateListener { paint(it.animatedValue as Int) }
            start()
        }
    }

    /** For a new page: the old colour fades, unless it was scrolled away already. */
    fun leave() {
        if (scrolled > 0) {
            animator?.cancel()
            paint(Color.TRANSPARENT)
            moveUp(0)
        } else {
            fadeTo(ColorUtils.setAlphaComponent(shown, 0))
        }
    }

    fun moveUp(offset: Int) {
        scrolled = offset
        place()
    }

    private fun place() {
        translationY = -(inset + scrolled).toFloat()
    }

    private fun paint(colour: Int) {
        shown = colour
        gradient.colors = intArrayOf(colour, ColorUtils.setAlphaComponent(colour, 0))
        // Half a screen of nothing still takes a slow GPU a third of each frame.
        visibility = if (Color.alpha(colour) == 0) INVISIBLE else VISIBLE
    }

    private companion object {
        const val FADE_MS = 250L
    }
}
