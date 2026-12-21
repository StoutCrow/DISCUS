/*
 * PlayerMotion.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.animation.ValueAnimator
import android.graphics.Outline
import android.graphics.drawable.GradientDrawable
import android.view.View
import android.view.ViewOutlineProvider
import android.view.animation.DecelerateInterpolator
import android.view.animation.LinearInterpolator
import androidx.core.graphics.ColorUtils
import com.google.android.material.color.MaterialColors

/**
 * The look behind and around the player's cover. By default the cover's colour is a still glow
 * from the top of the screen. With [rich] on, the cover leaves a margin where the colours drift
 * while music plays, it shrinks when paused, and a new cover settles into place.
 */
class PlayerMotion(private val cover: View, private val backdrop: View) {
    private var rich = false
    private var playing = false
    private var visible = false
    private var accent: Int? = null
    private var palette: IntArray? = null
    private var shownPalette: IntArray? = null
    private var coverKey: String? = null
    private var skipSettle = false

    private var bleed: GradientDrawable? = null
    private var glow: CoverGlow? = null
    private var drift: ValueAnimator? = null
    private var recolour: ValueAnimator? = null
    private var scale: ValueAnimator? = null

    fun setRich(on: Boolean) {
        if (rich == on) return
        rich = on
        cover.outlineProvider = if (on) roundedCorners else ViewOutlineProvider.BACKGROUND
        cover.clipToOutline = on
        showBackdrop()
        scaleCover(restScale())
    }

    fun setPlaying(on: Boolean) {
        if (playing == on) return
        playing = on
        updateDrift()
        scaleCover(restScale())
    }

    /** Only a visible player moves. */
    fun setVisible(on: Boolean) {
        visible = on
        updateDrift()
    }

    /** The accent in use now, or null for no cover colour; called for each step of its fade. */
    fun setAccent(colour: Int?) {
        accent = colour
        if (colour == null) palette = null
        if (!rich || colour == null) showBackdrop()
    }

    /** The cover's colours for the moving background. */
    fun setPalette(colours: IntArray) {
        palette = colours
        if (rich) showBackdrop()
    }

    /** The finger already slid the next cover in: it needs no second entrance. */
    fun coverWasSwiped() {
        skipSettle = true
    }

    fun setCover(key: String?) {
        if (key == coverKey) return
        val first = coverKey == null
        coverKey = key
        val settle = rich && !first && !skipSettle
        skipSettle = false
        if (settle) {
            scale?.cancel()
            setScale(restScale() * SETTLE_FROM)
            scaleCover(restScale())
        }
    }

    /** Stops everything and takes the colours off the shared background view. */
    fun release() {
        listOf(drift, recolour, scale).forEach { it?.cancel() }
        drift = null
        backdrop.background = null
    }

    private val roundedCorners = object : ViewOutlineProvider() {
        override fun getOutline(view: View, outline: Outline) {
            val radius = CORNER_DP * view.resources.displayMetrics.density
            outline.setRoundRect(0, 0, view.width, view.height, radius)
        }
    }

    private fun restScale() = when {
        !rich -> 1f
        playing -> PLAYING_SCALE
        else -> PAUSED_SCALE
    }

    private fun setScale(value: Float) {
        cover.scaleX = value
        cover.scaleY = value
    }

    private fun scaleCover(target: Float) {
        scale?.cancel()
        if (cover.scaleX == target) return
        scale = ValueAnimator.ofFloat(cover.scaleX, target).apply {
            duration = SCALE_MS
            interpolator = DecelerateInterpolator(2f)
            addUpdateListener { setScale(it.animatedValue as Float) }
            start()
        }
    }

    private fun showBackdrop() {
        val colours = palette
        if (rich && colours != null) {
            showGlow(colours)
        } else {
            recolour?.cancel()
            shownPalette = null
            glow = null
            showBleed(accent)
        }
        updateDrift()
    }

    private fun base() = MaterialColors.getColor(backdrop, android.R.attr.colorBackground)

    private fun showBleed(colour: Int?) {
        if (colour == null) {
            backdrop.background = null
            bleed = null
            return
        }
        val base = base()
        val top = ColorUtils.blendARGB(base, colour, BLEED_STRENGTH)
        val drawable = bleed ?: GradientDrawable().also {
            it.orientation = GradientDrawable.Orientation.TOP_BOTTOM
            bleed = it
        }
        drawable.colors = intArrayOf(top, base, base)
        if (backdrop.background !== drawable) backdrop.background = drawable
    }

    private fun showGlow(colours: IntArray) {
        val drawable = glow ?: CoverGlow().also { glow = it }
        bleed = null
        if (backdrop.background !== drawable) backdrop.background = drawable
        val from = shownPalette
        if (from.contentEquals(colours)) return
        recolour?.cancel()
        val base = base()
        if (from == null) {
            shownPalette = colours
            drawable.setColours(base, colours)
            return
        }
        recolour = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = RECOLOUR_MS
            addUpdateListener {
                val step = it.animatedValue as Float
                val now = IntArray(colours.size) { i ->
                    ColorUtils.blendARGB(from[i], colours[i], step)
                }
                shownPalette = now
                drawable.setColours(base, now)
            }
            start()
        }
    }

    private fun updateDrift() {
        val target = glow
        if (target == null || !visible || !playing) {
            drift?.pause()
            return
        }
        val running = drift ?: ValueAnimator.ofFloat(0f, 1f).also { animator ->
            drift = animator
            animator.duration = DRIFT_MS
            animator.repeatCount = ValueAnimator.INFINITE
            animator.interpolator = LinearInterpolator()
            var last = 0L
            animator.addUpdateListener {
                // Slow movement looks the same at half the frames and costs half as much.
                if (it.currentPlayTime - last in 0 until FRAME_MS) return@addUpdateListener
                last = it.currentPlayTime
                glow?.phase = it.animatedValue as Float
            }
            animator.start()
        }
        if (running.isPaused) running.resume()
    }

    private companion object {
        // How much of the cover colour shows at the top of the still background (0 = none).
        const val BLEED_STRENGTH = 0.3f
        const val PLAYING_SCALE = 0.9f
        const val PAUSED_SCALE = 0.78f
        const val CORNER_DP = 14
        const val SETTLE_FROM = 0.92f
        const val SCALE_MS = 400L
        const val RECOLOUR_MS = 900L
        const val DRIFT_MS = 24_000L
        const val FRAME_MS = 30L
    }
}
