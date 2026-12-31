/*
 * CarLayout.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.content.Context
import android.util.AttributeSet
import android.view.MotionEvent
import android.widget.FrameLayout

/** The page of car mode. It rests when nobody touched it for a while. */
class CarLayout(context: Context, attrs: AttributeSet?) : FrameLayout(context, attrs) {
    var onRest: (Boolean) -> Unit = {}

    var resting = false
        private set(value) {
            if (field == value) return
            field = value
            onRest(value)
        }

    private val restSoon = Runnable { resting = true }

    /** Counts from now. */
    fun restLater() {
        removeCallbacks(restSoon)
        if (!resting) postDelayed(restSoon, REST_AFTER_MS)
    }

    fun rest() {
        stop()
        resting = true
    }

    fun wake() {
        resting = false
        restLater()
    }

    /** Nobody looks: it doesn't start to rest. */
    fun stop() {
        removeCallbacks(restSoon)
    }

    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        restLater()
        return super.dispatchTouchEvent(event)
    }

    override fun onDetachedFromWindow() {
        stop()
        super.onDetachedFromWindow()
    }

    companion object {
        const val REST_AFTER_MS = 20_000L
    }
}
