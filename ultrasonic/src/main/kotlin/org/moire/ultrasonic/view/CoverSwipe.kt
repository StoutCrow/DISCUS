package org.moire.ultrasonic.view

import android.annotation.SuppressLint
import android.view.MotionEvent
import android.view.VelocityTracker
import android.view.View
import android.view.ViewConfiguration
import android.view.ViewGroup
import android.view.animation.DecelerateInterpolator
import android.widget.FrameLayout
import android.widget.ImageView
import kotlin.math.abs
import org.moire.ultrasonic.domain.Track

private const val COMMIT_FRACTION = 0.35f
private const val FLING_DP_PER_S = 600
private const val SETTLE_MS = 200L
private const val EDGE_RESISTANCE = 0.3f

/**
 * Horizontal drag on the player cover: the cover follows the finger and the previous or next
 * cover slides in beside it. Release past 35% of the width, or with a fast fling, to switch.
 * Needs the cover's parent to be a FrameLayout; otherwise it only forwards touches.
 */
class CoverSwipe(
    private val cover: ImageView,
    /** The track [direction] steps away (+1 next, -1 previous) in play order, or null. */
    private val neighbour: (direction: Int) -> Track?,
    private val load: (ImageView, Track) -> Unit,
    /** Called after the swipe finished: +1 next, -1 previous. */
    private val onCommit: (direction: Int) -> Unit,
    private val forward: (MotionEvent) -> Boolean
) {
    private val slop = ViewConfiguration.get(cover.context).scaledTouchSlop
    private val flingPx = FLING_DP_PER_S * cover.resources.displayMetrics.density
    private val parent = cover.parent as? FrameLayout
    private val views = mapOf(1 to makeView(), -1 to makeView())
    private var downX = 0f
    private var downY = 0f
    private var dragging = false
    private var direction = 0
    private var tracker: VelocityTracker? = null

    /** A switch that is still animating. */
    private var pending: (() -> Unit)? = null

    private fun show(view: ImageView, track: Track) {
        view.tag = track.id
        load(view, track)
    }

    private fun flush() {
        val commit = pending ?: return
        pending = null
        commit()
    }

    private fun makeView(): ImageView? {
        val host = parent ?: return null
        return ImageView(cover.context).also {
            it.scaleType = cover.scaleType
            it.visibility = View.GONE
            it.importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
            host.addView(it, host.indexOfChild(cover) + 1)
        }
    }

    /** Loads the neighbours' covers, so they are ready when a drag starts. */
    fun preload() {
        views.forEach { (dir, view) ->
            val track = neighbour(dir)
            if (view != null && track != null) {
                show(view, track)
            } else {
                view?.tag = null
                view?.setImageDrawable(null)
            }
        }
    }

    /** Stops any drag and puts everything back; call when the screen goes away. */
    fun cancel() {
        cover.animate().cancel()
        views.values.forEach { it?.animate()?.cancel() }
        flush()
        reset()
    }

    @SuppressLint("ClickableViewAccessibility")
    fun onTouch(v: View, event: MotionEvent): Boolean {
        if (parent == null || (neighbour(1) == null && neighbour(-1) == null)) {
            return forward(event)
        }
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                // A new touch cuts the last animation short; its switch must still happen.
                cancel()
                downX = event.x
                downY = event.y
                dragging = false
                tracker?.recycle()
                tracker = VelocityTracker.obtain()
                tracker?.addMovement(event)
                return forward(event)
            }

            MotionEvent.ACTION_MOVE -> {
                tracker?.addMovement(event)
                val dx = event.x - downX
                if (!dragging && abs(dx) > slop && abs(dx) > abs(event.y - downY)) {
                    startDrag(v)
                }
                if (dragging) {
                    drag(dx)
                    return true
                }
            }

            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                tracker?.addMovement(event)
                if (dragging) {
                    finish(event.x - downX, event.actionMasked == MotionEvent.ACTION_UP)
                    return true
                }
                tracker?.recycle()
                tracker = null
            }
        }
        return forward(event)
    }

    private fun startDrag(v: View) {
        dragging = true
        v.cancelLongPress()
        v.isPressed = false
        v.parent?.requestDisallowInterceptTouchEvent(true)
        cover.animate().cancel()
        views.forEach { (dir, view) ->
            view ?: return@forEach
            view.animate().cancel()
            view.layoutParams = FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                cover.height
            )
            // The player may show the cover smaller and rounded; its neighbours match it.
            view.scaleX = cover.scaleX
            view.scaleY = cover.scaleY
            view.outlineProvider = cover.outlineProvider
            view.clipToOutline = cover.clipToOutline
            val track = neighbour(dir)
            if (track != null && (view.drawable == null || view.tag != track.id)) {
                show(view, track)
            }
            view.visibility = if (track != null) View.VISIBLE else View.GONE
        }
    }

    private fun drag(rawDx: Float) {
        val width = cover.width.toFloat()
        direction = if (rawDx < 0) 1 else -1
        val hasNeighbour = neighbour(direction) != null
        val dx = (if (hasNeighbour) rawDx else rawDx * EDGE_RESISTANCE).coerceIn(-width, width)
        cover.translationX = dx
        views.forEach { (dir, view) -> view?.translationX = dx + dir * width }
    }

    private fun finish(rawDx: Float, released: Boolean) {
        val width = cover.width.toFloat()
        tracker?.computeCurrentVelocity(1000)
        val vx = tracker?.xVelocity ?: 0f
        tracker?.recycle()
        tracker = null
        val dir = if (rawDx < 0) 1 else -1
        val fast = abs(vx) > flingPx && (vx < 0) == (rawDx < 0)
        val commit = released && neighbour(dir) != null &&
            (abs(rawDx) > width * COMMIT_FRACTION || fast)
        dragging = false
        val incoming = views[dir]
        if (commit) {
            cover.animate().translationX(-dir * width).setDuration(SETTLE_MS)
                .setInterpolator(DecelerateInterpolator()).start()
            pending = {
                // Hand the incoming picture to the cover, so it does not flash the old one.
                incoming?.drawable?.let(cover::setImageDrawable)
                reset()
                onCommit(dir)
            }
            incoming?.animate()?.translationX(0f)?.setDuration(SETTLE_MS)
                ?.setInterpolator(DecelerateInterpolator())
                ?.withEndAction { flush() }?.start() ?: flush()
        } else {
            cover.animate().translationX(0f).setDuration(SETTLE_MS)
                .setInterpolator(DecelerateInterpolator()).start()
            views[dir]?.animate()?.translationX(dir * width)?.setDuration(SETTLE_MS)
                ?.setInterpolator(DecelerateInterpolator())
                ?.withEndAction { reset() }?.start() ?: reset()
        }
    }

    private fun reset() {
        dragging = false
        cover.translationX = 0f
        views.values.forEach {
            it?.translationX = 0f
            it?.visibility = View.GONE
        }
    }
}
