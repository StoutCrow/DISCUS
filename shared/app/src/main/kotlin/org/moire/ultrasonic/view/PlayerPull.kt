/*
 * PlayerPull.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.animation.ValueAnimator
import android.view.MotionEvent
import android.view.VelocityTracker
import android.view.View
import android.view.ViewConfiguration
import android.view.animation.DecelerateInterpolator
import androidx.core.animation.doOnCancel
import androidx.core.animation.doOnEnd
import kotlin.math.abs

/**
 * Pulls the player down like a sheet: [content] follows the finger, goes back when it is let go
 * early, and else slides away before [onClosed]. [onMove] hears how far down it is.
 */
class PlayerPull(
    private val content: View,
    private val onMove: (Float) -> Unit,
    private val onClosed: () -> Unit
) {
    private val density = content.resources.displayMetrics.density
    private val slop = ViewConfiguration.get(content.context).scaledTouchSlop
    private var tracker: VelocityTracker? = null
    private var glide: ValueAnimator? = null
    private var downX = 0f
    private var downY = 0f

    /** Where the finger would be with the player at the top. */
    private var origin = 0f
    private var pulling = false
    private var closing = false

    /** Hears every touch that no control took. True while the finger has the player. */
    fun onTouch(event: MotionEvent): Boolean {
        if (closing) return true
        if (event.actionMasked == MotionEvent.ACTION_DOWN) begin(event)
        track(event)
        when (event.actionMasked) {
            MotionEvent.ACTION_MOVE -> move(event)
            MotionEvent.ACTION_UP -> return finish(letGo = true)
            MotionEvent.ACTION_CANCEL -> return finish(letGo = false)
        }
        return pulling
    }

    private fun begin(event: MotionEvent) {
        // A finger can catch the player on its way back.
        glide?.cancel()
        downX = event.rawX
        downY = event.rawY
        origin = event.rawY - content.translationY
        pulling = content.translationY > 0f
        tracker?.recycle()
        tracker = VelocityTracker.obtain()
    }

    // In places of the screen: the touched view moves along with the finger.
    private fun track(event: MotionEvent) {
        val onScreen = MotionEvent.obtain(event)
        onScreen.offsetLocation(event.rawX - event.x, event.rawY - event.y)
        tracker?.addMovement(onScreen)
        onScreen.recycle()
    }

    private fun move(event: MotionEvent) {
        val down = event.rawY - downY
        if (!pulling && down > slop && down > abs(event.rawX - downX)) {
            pulling = true
            // From here, so that the player does not jump by the slop.
            origin = event.rawY
        }
        if (pulling) place((event.rawY - origin).coerceAtLeast(0f))
    }

    private fun finish(letGo: Boolean): Boolean {
        val speed = tracker?.run {
            computeCurrentVelocity(SECOND_MS)
            yVelocity
        } ?: 0f
        tracker?.recycle()
        tracker = null
        if (!pulling) return false
        pulling = false
        val far = content.translationY > content.height * FAR
        val fast = speed > FAST_DP * density
        val upwards = speed < -FAST_DP * density
        val away = fast || (far && !upwards)
        if (letGo && away) close(speed) else slide(0f, BACK_MS)
        return true
    }

    /** Slides the player away, as fast as the finger threw it. */
    fun close(speed: Float = 0f) {
        if (closing) return
        closing = true
        glide?.cancel()
        val left = content.height - content.translationY
        // Slowing down, it covers the way in about twice the time of its first speed.
        val thrown = if (speed > 0f) (2 * SECOND_MS * left / speed).toLong() else AWAY_MS
        slide(content.height.toFloat(), thrown.coerceIn(QUICK_MS, AWAY_MS), onClosed)
    }

    private fun slide(to: Float, time: Long, then: () -> Unit = {}) {
        glide = ValueAnimator.ofFloat(content.translationY, to).apply {
            duration = time
            interpolator = DecelerateInterpolator()
            addUpdateListener { place(it.animatedValue as Float) }
            var stopped = false
            doOnCancel { stopped = true }
            doOnEnd { if (!stopped) then() }
            start()
        }
    }

    private fun place(down: Float) {
        content.translationY = down
        onMove(down)
    }

    fun release() {
        closing = true
        glide?.cancel()
        tracker?.recycle()
        tracker = null
    }

    private companion object {
        const val SECOND_MS = 1000
        const val FAR = 0.3f
        const val FAST_DP = 600
        const val BACK_MS = 260L
        const val AWAY_MS = 260L
        const val QUICK_MS = 120L
    }
}
