/*
 * CoverLift.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.content.Context
import android.graphics.Canvas
import android.view.Gravity
import android.view.HapticFeedbackConstants
import android.view.LayoutInflater
import android.view.MotionEvent
import android.view.VelocityTracker
import android.view.View
import android.view.ViewConfiguration
import android.view.ViewGroup
import android.view.animation.DecelerateInterpolator
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.updatePadding
import kotlin.math.abs
import org.moire.ultrasonic.R

/** A place the lifted cover can be dropped on. */
data class DropTarget(val id: String, val name: String)

/**
 * Pulls the cover up off the player: the places it can go to show above it, and it goes to the
 * one it is dropped on or flicked at. With no [targets] it leaves the finger to others.
 */
class CoverLift(
    private val page: View,
    private val cover: () -> RoundedCoverView?,
    private val targets: () -> List<DropTarget>,
    private val animates: () -> Boolean,
    private val onDropped: (DropTarget) -> Unit
) {
    private val density = page.resources.displayMetrics.density
    private val slop = ViewConfiguration.get(page.context).scaledTouchSlop
    private var tracker: VelocityTracker? = null
    private var downX = 0f
    private var downY = 0f
    private var lifted: Lifted? = null

    /** Hears the touches on the cover. True while the finger has it. */
    fun onTouch(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> begin(event)

            MotionEvent.ACTION_MOVE -> {
                track(event)
                if (lifted == null && goesUp(event)) lifted = lift()
                lifted?.follow(event.rawX - downX, event.rawY - downY)
            }

            MotionEvent.ACTION_UP -> return end(speed(event))

            MotionEvent.ACTION_CANCEL -> return end(null)
        }
        return lifted != null
    }

    private fun begin(event: MotionEvent) {
        lifted?.remove()
        lifted = null
        downX = event.rawX
        downY = event.rawY
        tracker?.recycle()
        tracker = VelocityTracker.obtain()
        track(event)
    }

    private fun track(event: MotionEvent) {
        val onScreen = MotionEvent.obtain(event)
        onScreen.offsetLocation(event.rawX - event.x, event.rawY - event.y)
        tracker?.addMovement(onScreen)
        onScreen.recycle()
    }

    private fun goesUp(event: MotionEvent): Boolean {
        val up = downY - event.rawY
        return up > slop && up > abs(event.rawX - downX)
    }

    private fun lift(): Lifted? {
        val places = targets()
        val view = cover()
        val window = page.rootView.findViewById<FrameLayout>(android.R.id.content)
        if (places.isEmpty() || view == null || window == null) return null
        view.performHapticFeedback(HapticFeedbackConstants.LONG_PRESS)
        return Lifted(view, places, window)
    }

    private fun speed(event: MotionEvent): Float {
        track(event)
        return tracker?.run {
            computeCurrentVelocity(SECOND_MS)
            yVelocity
        } ?: 0f
    }

    /** [speed] is null when the finger was taken away from here. */
    private fun end(speed: Float?): Boolean {
        tracker?.recycle()
        tracker = null
        val up = lifted ?: return false
        lifted = null
        val flicked = speed != null && speed < -FLICK_DP * density
        val target = if (speed == null) null else up.over ?: up.nearest().takeIf { flicked }
        if (target == null) up.back() else up.into(target)
        return true
    }

    fun release() {
        lifted?.remove()
        lifted = null
        tracker?.recycle()
        tracker = null
    }

    /** The cover in the air, and the places above it, over everything else on the screen. */
    private inner class Lifted(
        private val original: RoundedCoverView,
        places: List<DropTarget>,
        private val window: FrameLayout
    ) {
        private val sheet = FrameLayout(window.context)
        private val copy = CoverCopy(window.context, original)
        private val row = LinearLayout(page.context)
        private val time = if (animates()) MOVE_MS else 0L

        /** The place under the finger. */
        var over: DropTarget? = null
            private set

        init {
            val inWindow = IntArray(2).also(window::getLocationOnScreen)
            val start = IntArray(2)
            // Not of the cover itself, which may be turned.
            (original.parent as View).getLocationOnScreen(start)
            sheet.setBackgroundColor(SHADE)
            sheet.alpha = 0f
            sheet.animate().alpha(1f).setDuration(time)
            row.gravity = Gravity.CENTER
            row.updatePadding(top = topInset() + (ROW_TOP_DP * density).toInt())
            places.forEach { row.addView(chip(it)) }
            sheet.addView(copy, FrameLayout.LayoutParams(original.width, original.height))
            // In front, so that the name can be read with the cover on it.
            sheet.addView(row, wide())
            copy.x = (start[0] - inWindow[0]).toFloat()
            copy.y = (start[1] - inWindow[1]).toFloat()
            copy.pivotX = downX - start[0]
            copy.pivotY = downY - start[1]
            copy.animate().scaleX(SMALL).scaleY(SMALL).setDuration(time)
                .setInterpolator(DecelerateInterpolator())
            window.addView(
                sheet,
                FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.MATCH_PARENT
                )
            )
            original.alpha = 0f
        }

        private val homeX = copy.x
        private val homeY = copy.y

        private fun wide() = FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT
        )

        private fun topInset() = ViewCompat.getRootWindowInsets(window)
            ?.getInsets(WindowInsetsCompat.Type.systemBars())?.top ?: 0

        // The page's own inflater: the player is dark in every theme.
        private fun chip(place: DropTarget): View = LayoutInflater.from(page.context)
            .inflate(R.layout.player_drop_target, row, false).also {
                it.findViewById<TextView>(R.id.drop_target_name).text = place.name
                it.tag = place
            }

        fun follow(dx: Float, dy: Float) {
            copy.x = homeX + dx
            copy.y = homeY + dy
            val under = chips().find { it.holds(downX + dx, downY + dy) }?.tag as? DropTarget
            if (under == over) return
            over = under
            if (under != null) row.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
            chips().forEach { it.isActivated = it.tag == under }
        }

        private fun chips() = (0 until row.childCount).map(row::getChildAt)

        private fun View.holds(x: Float, y: Float): Boolean {
            val at = IntArray(2).also(::getLocationOnScreen)
            val room = ROOM_DP * density
            return x > at[0] - room && x < at[0] + width + room && y < at[1] + height + room
        }

        fun nearest(): DropTarget? {
            val middle = copy.x + copy.pivotX
            return chips().minByOrNull { abs(it.x + it.width / 2f - middle) }?.tag as? DropTarget
        }

        fun into(target: DropTarget) {
            val chip = chips().first { it.tag == target }
            chip.isActivated = true
            copy.animate().scaleX(GONE).scaleY(GONE).alpha(0f)
                .x(chip.x + chip.width / 2f - copy.pivotX)
                .y(row.y + chip.y + chip.height / 2f - copy.pivotY)
                .setDuration(time).withEndAction {
                    onDropped(target)
                    leave()
                }
        }

        fun back() {
            copy.animate().x(homeX).y(homeY).scaleX(1f).scaleY(1f).setDuration(time)
                .withEndAction(::leave)
        }

        private fun leave() {
            original.alpha = 1f
            copy.visibility = View.INVISIBLE
            sheet.animate().alpha(0f).setDuration(time).withEndAction(::remove)
        }

        fun remove() {
            original.alpha = 1f
            copy.animate().setListener(null).cancel()
            sheet.animate().cancel()
            window.removeView(sheet)
        }
    }

    /** The cover as it looks now. Drawn once into its layer, so moving it costs little. */
    private class CoverCopy(context: Context, private val cover: RoundedCoverView) :
        View(context) {
        init {
            setLayerType(LAYER_TYPE_HARDWARE, null)
            outlineProvider = cover.outlineProvider
            clipToOutline = cover.clipToOutline
            rotation = cover.rotation
        }

        override fun onDraw(canvas: Canvas) = cover.draw(canvas)
    }

    private companion object {
        const val SECOND_MS = 1000
        const val FLICK_DP = 700
        const val MOVE_MS = 220L
        const val SMALL = 0.45f
        const val GONE = 0.08f
        const val ROW_TOP_DP = 24
        const val ROOM_DP = 24
        const val SHADE = 0xB3000000.toInt()
    }
}
