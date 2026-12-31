/*
 * SoundRing.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.os.SystemClock
import android.util.AttributeSet
import android.view.View
import androidx.core.graphics.ColorUtils
import kotlin.math.min
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.SoundLevels
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.ThemeSettings
import org.moire.ultrasonic.visual.Reactivity

/**
 * The visualizer: it moves around the record with the music, deep sounds at the bottom and high
 * ones at the top, the same on both sides. It lies behind the covers and is as large. What it
 * looks like is a [RingStyle].
 */
class SoundRing(context: Context, attrs: AttributeSet?) : View(context, attrs) {
    /** All of these have to hold: playing, on screen, allowed by the battery and settings. */
    var playing = false
        set(value) = change { field = value }
    var visible = false
        set(value) = change { field = value }
    var allowed = false
        set(value) = change { field = value }

    /** Something lies over the record. */
    var covered = false
        set(value) = change { field = value }

    /** No finger moves the covers. */
    var settled = true
        set(value) = change { field = value }

    var colour = 0
        set(value) {
            field = value
            setPalette(CoverColor.visualizerPalette(null, value))
        }

    /** The height above and below this view that it may draw over. */
    var spare = 0

    /** The height it needs above and below the covers. */
    val leastRoom get() = (LEAST_DP * density).toInt()

    private val density = resources.displayMetrics.density
    private val margin = resources.getDimensionPixelSize(R.dimen.player_cover_margin)

    // Square ends: round ones cost a weak phone almost twice as much.
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { strokeCap = Paint.Cap.BUTT }
    private val dynamics = VisualizerDynamics(SoundLevels.BANDS)
    private val frame = RingFrame(dynamics.shown, dynamics.peaks)
    private var art = RingStyle.BARS.create(density)
    private var strength = 0f
    private var last = 0L

    private val shownPalette = IntArray(PALETTE_SIZE)
    private val fromPalette = IntArray(PALETTE_SIZE)
    private val targetPalette = IntArray(PALETTE_SIZE)
    private var hasPalette = false
    private var paletteFade = 1f

    fun setStyle(style: RingStyle) {
        art = style.create(density)
        dynamics.gain = Reactivity.parse(ThemeSettings.reactivity).gain
        invalidate()
    }

    /** Smoothly transitions to a 3-colour album-art palette `[primary, secondary, highlight]`. */
    fun setPalette(colours: IntArray) {
        if (colours.size < PALETTE_SIZE) return
        if (!hasPalette) {
            for (i in 0 until PALETTE_SIZE) {
                shownPalette[i] = colours[i]
                fromPalette[i] = colours[i]
                targetPalette[i] = colours[i]
            }
            hasPalette = true
            paletteFade = 1f
        } else if (!targetPalette.contentEquals(colours)) {
            for (i in 0 until PALETTE_SIZE) {
                fromPalette[i] = shownPalette[i]
                targetPalette[i] = colours[i]
            }
            paletteFade = 0f
        }
        paint.color = shownPalette[0]
        invalidate()
    }

    private val runs get() = playing && visible && allowed && !covered && settled

    private inline fun change(set: () -> Unit) {
        val before = runs
        set()
        SoundLevels.wanted = playing && visible && allowed && !covered
        if (runs != before) invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val now = SystemClock.uptimeMillis()
        // After a rest there is no time to catch up with.
        val passed = if (last == 0L) FRAME_MS else min(now - last, LONGEST_MS).coerceAtLeast(1L)
        last = now
        strength += ((if (runs) 1f else 0f) - strength) * part(passed, FADE_MS)
        if (!runs && strength < GONE) {
            strength = 0f
            dynamics.reset()
            return
        }
        dynamics.update(SoundLevels.now(), passed)
        updatePalette(passed)
        place()
        paint.alpha = (ALPHA * strength).toInt()
        frame.passed = passed
        frame.bass = dynamics.bass
        frame.mid = dynamics.mid
        frame.treble = dynamics.treble
        frame.beat = dynamics.beat
        frame.primaryColour = shownPalette[0]
        frame.secondaryColour = shownPalette[1]
        frame.highlightColour = shownPalette[2]
        art.draw(canvas, frame, paint)
        postInvalidateOnAnimation()
    }

    private fun updatePalette(passed: Long) {
        if (!hasPalette || paletteFade >= 1f) return
        paletteFade = (paletteFade + passed / COLOUR_FADE_MS).coerceAtMost(1f)
        for (i in 0 until PALETTE_SIZE) {
            shownPalette[i] = ColorUtils.blendARGB(fromPalette[i], targetPalette[i], paletteFade)
        }
    }

    private fun place() {
        val record = min(width - 2 * margin, height) / 2f * RoundedCoverView.DISC
        frame.x = width / 2f
        frame.y = height / 2f
        frame.from = record + GAP_DP * density
        val free = min(frame.x, frame.y + spare) - frame.from - EDGE_DP * density
        frame.room = free.coerceIn(0f, LONGEST_DP * density)
        frame.strength = strength
    }

    override fun onDetachedFromWindow() {
        SoundLevels.wanted = false
        super.onDetachedFromWindow()
    }

    private companion object {
        const val PALETTE_SIZE = 3
        const val GAP_DP = 6
        const val EDGE_DP = 2
        const val LEAST_DP = 12
        const val LONGEST_DP = 32
        const val ALPHA = 225
        const val FADE_MS = 150f
        const val COLOUR_FADE_MS = 320f
        const val FRAME_MS = 16L
        const val LONGEST_MS = 100L
        const val GONE = 0.02f
    }
}
