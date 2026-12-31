/*
 * PlayerMotion.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.animation.Animator
import android.animation.AnimatorListenerAdapter
import android.animation.ValueAnimator
import android.view.View
import android.view.animation.PathInterpolator
import android.widget.TextView
import androidx.core.graphics.ColorUtils
import com.google.android.material.R as MaterialR
import com.google.android.material.color.MaterialColors
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.RichMotion

/**
 * The look behind and around the player's cover. The cover's colours fill the screen, softened
 * towards the theme's own background so that text stays readable. With [rich] on, they drift
 * while music plays and the cover shrinks when paused.
 */
class PlayerMotion(private val cover: View, private val backdrop: View) {
    private var rich = false
    private var playing = false
    private var visible = false
    private var lyrics = false
    private var shown: IntArray? = null
    private var lastTrackKey: String? = null

    private val glow = CoverGlow()
    private var recolour: ValueAnimator? = null
    private var scale: ValueAnimator? = null

    fun setRich(on: Boolean) {
        rich = on
        glow.drifts = on
        updateDrift()
        scaleCover()
    }

    fun setPlaying(on: Boolean) {
        if (playing == on) return
        playing = on
        updateDrift()
        scaleCover()
    }

    /** Behind lyrics the cover dims, and on a weak phone the colours hold still. */
    fun setLyrics(on: Boolean) {
        lyrics = on
        cover.alpha = if (on) BEHIND_LYRICS else 1f
        // The moving text would otherwise have the dimmed cover blended again for each frame.
        cover.setLayerType(if (on) View.LAYER_TYPE_HARDWARE else View.LAYER_TYPE_NONE, null)
        updateDrift()
    }

    /** Only a visible player moves. */
    fun setVisible(on: Boolean) {
        visible = on
        updateDrift()
    }

    /**
     * The cover's colours (CoverColor.palette), or null for the plain background. They [fade]
     * in, except while a finger moves the covers: then each step is already a small one.
     */
    fun setColours(colours: IntArray?, fade: Boolean) {
        recolour?.cancel()
        // From the cover, not the backdrop: the player is dark in every theme.
        val text = MaterialColors.getColor(cover, MaterialR.attr.colorOnSurface)
        val target = colours?.let { all -> IntArray(all.size) { CoverColor.wash(text, all[it]) } }
            ?: MaterialColors.getColor(cover, android.R.attr.colorBackground)
                .let { intArrayOf(it, it, it) }
        val from = shown
        if (backdrop.background !== glow) backdrop.background = glow
        if (!fade || from == null || from.contentEquals(target)) {
            paint(target)
            return
        }
        recolour = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = RECOLOUR_MS
            addUpdateListener {
                val step = it.animatedValue as Float
                paint(IntArray(target.size) { i -> ColorUtils.blendARGB(from[i], target[i], step) })
            }
            start()
        }
    }

    /** The card behind the player goes down with it. */
    fun setPull(down: Float) {
        glow.pull = down
    }

    /**
     * Updates [titleView] and [artistView] with a vertical slide on track change, deduplicated
     * by [trackKey] and respecting system animator settings.
     */
    fun updateTrackText(
        trackKey: String?,
        forward: Boolean,
        titleView: TextView,
        artistView: TextView,
        title: CharSequence?,
        artist: CharSequence?,
    ) {
        val previousKey = lastTrackKey
        lastTrackKey = trackKey
        titleView.animate().cancel()
        artistView.animate().cancel()
        titleView.text = title
        artistView.text = artist

        val animate = previousKey != null &&
            trackKey != null &&
            previousKey != trackKey &&
            ValueAnimator.areAnimatorsEnabled()
        if (!animate) {
            titleView.setLayerType(View.LAYER_TYPE_NONE, null)
            artistView.setLayerType(View.LAYER_TYPE_NONE, null)
            titleView.translationX = 0f
            titleView.translationY = 0f
            titleView.alpha = 1f
            artistView.translationX = 0f
            artistView.translationY = 0f
            artistView.alpha = 1f
            return
        }

        val density = titleView.resources.displayMetrics.density
        val slideX = (if (forward) TRACK_SLIDE_X_DP else -TRACK_SLIDE_X_DP) * density
        val slideY = (if (forward) TRACK_SLIDE_DP else -TRACK_SLIDE_DP) * density
        val interpolator = PathInterpolator(0.22f, 1f, 0.36f, 1f)
        for (view in arrayOf(titleView, artistView)) {
            view.setLayerType(View.LAYER_TYPE_HARDWARE, null)
            view.translationX = slideX
            view.translationY = slideY
            view.alpha = 0f
            view.animate()
                .translationX(0f)
                .translationY(0f)
                .alpha(1f)
                .setDuration(TRACK_SLIDE_MS)
                .setInterpolator(interpolator)
                .withEndAction { view.setLayerType(View.LAYER_TYPE_NONE, null) }
                .start()
        }
    }

    /** Stops everything and takes the colours off the shared background view. */
    fun release() {
        backdrop.removeCallbacks(driftStep)
        recolour?.cancel()
        scale?.cancel()
        lastTrackKey = null
        backdrop.background = null
    }

    private fun paint(colours: IntArray) {
        shown = colours
        glow.cardTop = backdrop.paddingTop.toFloat()
        glow.corner = CORNER_DP * backdrop.resources.displayMetrics.density
        glow.setColours(colours)
    }

    private fun scaleCover() {
        val paused = rich && !playing
        val targetScale = if (paused) PAUSED_SCALE else 1f
        val targetLift = if (paused) PAUSED_LIFT_DP * cover.resources.displayMetrics.density else 0f
        scale?.cancel()
        if (cover.scaleX == targetScale && cover.translationY == targetLift) return
        val startScale = cover.scaleX
        val startLift = cover.translationY
        cover.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        scale = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = SCALE_MS
            interpolator = PathInterpolator(0.22f, 1f, 0.36f, 1f)
            addUpdateListener {
                val t = it.animatedValue as Float
                val s = startScale + (targetScale - startScale) * t
                cover.scaleX = s
                cover.scaleY = s
                cover.translationY = startLift + (targetLift - startLift) * t
            }
            addListener(object : AnimatorListenerAdapter() {
                override fun onAnimationEnd(animation: Animator) {
                    if (!lyrics) cover.setLayerType(View.LAYER_TYPE_NONE, null)
                }

                override fun onAnimationCancel(animation: Animator) {
                    if (!lyrics) cover.setLayerType(View.LAYER_TYPE_NONE, null)
                }
            })
            start()
        }
    }

    // A timer, not an animator: the blur moves so slowly that 20 steps a second look smooth,
    // and every step redraws the whole screen.
    private val driftStep = object : Runnable {
        override fun run() {
            glow.phase = (glow.phase + DRIFT_STEP_MS.toFloat() / DRIFT_MS) % 1f
            backdrop.postDelayed(this, DRIFT_STEP_MS)
        }
    }

    private fun updateDrift() {
        backdrop.removeCallbacks(driftStep)
        // The lyrics redraw on every frame already; both together stutter on a weak phone.
        val busy = lyrics && RichMotion.weakPhone
        val moves = rich && visible && playing
        if (moves && !busy) backdrop.postDelayed(driftStep, DRIFT_STEP_MS)
    }

    private companion object {
        const val CORNER_DP = 24
        const val BEHIND_LYRICS = 0.16f
        const val PAUSED_SCALE = 0.90f
        const val PAUSED_LIFT_DP = 4f
        const val SCALE_MS = 380L
        const val RECOLOUR_MS = 340L
        const val TRACK_SLIDE_DP = 6f
        const val TRACK_SLIDE_X_DP = 16f
        const val TRACK_SLIDE_MS = 380L
        const val DRIFT_MS = 24_000L
        const val DRIFT_STEP_MS = 50L
    }
}
