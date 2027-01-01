/*
 * GrooveView.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.content.Context
import android.os.Handler
import android.os.Looper
import android.util.AttributeSet
import android.view.View
import android.widget.FrameLayout
import androidx.annotation.ColorInt
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.UiUtil.themeColor

/**
 * The groove (docs: UX-DESIGN.md section 1): a 2 dp line that fills with the current track's
 * progress. The background is the unplayed track; one child is the played part, moved only by
 * its scaleX, so a tick is a render property change with no layout and no redraw.
 *
 * It ticks every [tickMs] (the effective profile's progressIntervalMs: 1 s Simple, 500 ms
 * Complex) only while visible and playing. Paused, hidden or in the background it does nothing;
 * call [refresh] when the play state or the track changes. Decorative for accessibility: the
 * text next to it carries the state.
 */
class GrooveView @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) :
    FrameLayout(context, attrs) {

    /** Where the track is. [durationMs] of 0 or less means unknown. */
    data class Progress(val positionMs: Long, val durationMs: Long, val playing: Boolean)

    /** Read on every tick; null means nothing is playing. */
    var source: (() -> Progress?)? = null

    var tickMs: Long = DEFAULT_TICK_MS

    private val played = View(context).apply {
        pivotX = 0f
        scaleX = 0f
    }
    private var shown = false
    private val tick = Runnable { update() }

    init {
        addView(played, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT))
        importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
        setColors(
            context.themeColor(R.attr.groovePlayedColor),
            context.themeColor(R.attr.grooveTrackColor)
        )
    }

    /** [played] is ink in Simple or the clamped cover colour in Complex. */
    fun setColors(@ColorInt played: Int, @ColorInt track: Int) {
        this.played.setBackgroundColor(played)
        setBackgroundColor(track)
    }

    /** Read the source now and tick again only if playing and visible. */
    fun refresh() {
        mainHandler.removeCallbacks(tick)
        update()
    }

    /** The played share now on screen, 0 to 1. */
    val fraction: Float get() = played.scaleX

    private fun update() {
        val progress = source?.invoke()
        played.scaleX = fractionOf(progress)
        if (progress?.playing == true && shown) mainHandler.postDelayed(tick, tickMs)
    }

    // Covers own visibility, ancestors and the window: false when the app goes to background.
    override fun onVisibilityAggregated(isVisible: Boolean) {
        super.onVisibilityAggregated(isVisible)
        shown = isVisible
        refresh()
    }

    override fun onDetachedFromWindow() {
        shown = false
        mainHandler.removeCallbacks(tick)
        super.onDetachedFromWindow()
    }

    companion object {
        const val DEFAULT_TICK_MS = 1000L
        private val mainHandler by lazy { Handler(Looper.getMainLooper()) }

        fun fractionOf(progress: Progress?): Float {
            if (progress == null || progress.durationMs <= 0) return 0f
            return (progress.positionMs.toFloat() / progress.durationMs).coerceIn(0f, 1f)
        }
    }
}
