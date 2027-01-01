/*
 * TabSwiper.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.activity

import android.graphics.Rect
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.view.ViewGroup
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.bottomnavigation.BottomNavigationView
import kotlin.math.abs
import org.moire.ultrasonic.adapters.TrackViewHolder

private const val SWITCH_DP = 72
private const val CLAIM_SLOPS = 2

/**
 * A sideways swipe on a tab's first screen moves to the neighbouring tab, or first through the
 * lists [inside] this one. It stays out of the
 * way of anything that already uses sideways movement: shelves and other horizontal scrollers,
 * song rows (they swipe) and everything below the content, such as the mini player.
 */
class TabSwiper(
    private val content: () -> View?,
    private val tabs: () -> BottomNavigationView?,
    private val enabled: () -> Boolean,
    /** Moves by one place within the tab, if there is one. */
    private val inside: (Int) -> Boolean,
    /** Called right before a swipe changes the tab. */
    private val onSwitch: () -> Unit
) {
    private var downX = 0f
    private var downY = 0f
    private var watching = false
    private var claimed = false

    /** True when the swipe took the event over; [cancel] then releases the pressed views. */
    fun onTouch(event: MotionEvent, cancel: (MotionEvent) -> Unit): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                claimed = false
                downX = event.rawX
                downY = event.rawY
                watching = enabled() && startsOnFreeContent()
            }

            MotionEvent.ACTION_POINTER_DOWN -> watching = false

            MotionEvent.ACTION_MOVE -> if (watching && !claimed) claim(event, cancel)

            MotionEvent.ACTION_UP -> if (claimed) switchTab(event.rawX - downX)
        }
        return claimed
    }

    private fun claim(event: MotionEvent, cancel: (MotionEvent) -> Unit) {
        val view = content() ?: return
        val slop = ViewConfiguration.get(view.context).scaledTouchSlop
        val dx = abs(event.rawX - downX)
        val dy = abs(event.rawY - downY)
        // Once it has gone vertical it is a scroll, whatever the finger does later.
        if (dy > slop && dy > dx) watching = false
        if (!watching || dx <= slop * CLAIM_SLOPS || dx <= dy * 2) return
        claimed = true
        val up = MotionEvent.obtain(event)
        up.action = MotionEvent.ACTION_CANCEL
        cancel(up)
        up.recycle()
    }

    private fun switchTab(dx: Float) {
        val bar = tabs() ?: return
        if (abs(dx) < SWITCH_DP * bar.resources.displayMetrics.density) return
        val step = if (dx < 0) 1 else -1
        if (inside(step)) return
        val menu = bar.menu
        val current = (0 until menu.size()).indexOfFirst {
            menu.getItem(it).itemId == bar.selectedItemId
        }
        val next = current + step
        if (current >= 0 && next in 0 until menu.size()) {
            onSwitch()
            bar.selectedItemId = menu.getItem(next).itemId
        }
    }

    private fun startsOnFreeContent(): Boolean {
        val view = content() ?: return false
        return contains(view) && !usesSideways(view)
    }

    private fun contains(view: View): Boolean {
        val bounds = Rect()
        return view.isShown && view.getGlobalVisibleRect(bounds) &&
            bounds.contains(downX.toInt(), downY.toInt())
    }

    private fun usesSideways(view: View): Boolean {
        if (view.canScrollHorizontally(1) || view.canScrollHorizontally(-1)) return true
        if (view is RecyclerView && onSongRow(view)) return true
        if (view !is ViewGroup) return false
        return (0 until view.childCount).map(view::getChildAt)
            .any { contains(it) && usesSideways(it) }
    }

    private fun onSongRow(list: RecyclerView): Boolean =
        (0 until list.childCount).map(list::getChildAt)
            .any { contains(it) && list.getChildViewHolder(it) is TrackViewHolder }
}
