/*
 * PlayerMotion.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.animation.ValueAnimator
import android.view.View
import android.view.animation.DecelerateInterpolator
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

    /** Stops everything and takes the colours off the shared background view. */
    fun release() {
        backdrop.removeCallbacks(driftStep)
        recolour?.cancel()
        scale?.cancel()
        backdrop.background = null
    }

    private fun paint(colours: IntArray) {
        shown = colours
        glow.cardTop = backdrop.paddingTop.toFloat()
        glow.corner = CORNER_DP * backdrop.resources.displayMetrics.density
        glow.setColours(colours)
    }

    private fun scaleCover() {
        val target = if (rich && !playing) PAUSED_SCALE else 1f
        scale?.cancel()
        if (cover.scaleX == target) return
        scale = ValueAnimator.ofFloat(cover.scaleX, target).apply {
            duration = SCALE_MS
            interpolator = DecelerateInterpolator(2f)
            addUpdateListener {
                cover.scaleX = it.animatedValue as Float
                cover.scaleY = cover.scaleX
            }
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
        const val PAUSED_SCALE = 0.88f
        const val SCALE_MS = 400L
        const val RECOLOUR_MS = 300L
        const val DRIFT_MS = 24_000L
        const val DRIFT_STEP_MS = 50L
    }
}
