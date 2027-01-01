/*
 * FeatureTour.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.annotation.SuppressLint
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PointF
import android.graphics.Rect
import android.graphics.RectF
import android.view.FocusFinder
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.ViewTreeObserver
import android.widget.FrameLayout
import android.widget.TextView
import androidx.activity.ComponentActivity
import androidx.activity.OnBackPressedCallback
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.children
import androidx.core.view.isInvisible
import androidx.core.view.isVisible
import com.google.android.material.color.MaterialColors
import kotlin.math.max
import kotlin.math.min
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.StringSetting

/** The tour comes in two parts: on Home the first time, and in the player the first time. */
enum class TourPart { HOME, PLAYER }

/** One label: what it says, and the control it points at. One that is not on the screen is left out. */
class TourStep(val title: Int, val text: Int, val control: () -> View?)

/** Which part is due. Skip ends the whole tour for good; Settings starts it over. */
object FeatureTour {
    private var kept by StringSetting("feature_tour", "")

    fun due(): TourPart? = due(kept)

    fun due(kept: String): TourPart? = when (kept) {
        DONE -> null
        PLAYER -> TourPart.PLAYER
        else -> TourPart.HOME
    }

    fun after(part: TourPart, skipped: Boolean) =
        if (part == TourPart.HOME && !skipped) PLAYER else DONE

    fun close(part: TourPart, skipped: Boolean) {
        kept = after(part, skipped)
    }

    fun replay() {
        kept = ""
    }

    /** Where the label goes: below its control, else above, else beside it, always inside [room]. */
    fun place(at: RectF, width: Float, height: Float, room: RectF, gap: Float): PointF {
        fun within(v: Float, size: Float, from: Float, to: Float) =
            max(from + gap, min(v, to - size - gap))
        val x = within(at.centerX() - width / 2, width, room.left, room.right)
        val below = at.bottom + gap
        val above = at.top - gap - height
        if (below + height + gap <= room.bottom) return PointF(x, below)
        if (above >= room.top + gap) return PointF(x, above)
        val right = at.right + gap
        val side = if (right + width + gap <= room.right) right else at.left - gap - width
        return PointF(
            within(side, width, room.left, room.right),
            within(at.centerY() - height / 2, height, room.top, room.bottom)
        )
    }

    private const val PLAYER = "player"
    private const val DONE = "done"
}

/**
 * Lies over the whole screen: dims it, rings one control at a time and says what it does. Nothing
 * under it can be pressed or focused meanwhile; the music plays on. Back is Skip.
 */
@SuppressLint("ViewConstructor") // made by show() only
class TourLayer private constructor(
    private val activity: ComponentActivity,
    private val part: TourPart,
    private val steps: List<TourStep>,
    private val content: ViewGroup
) : FrameLayout(activity),
    ViewTreeObserver.OnPreDrawListener {
    private val density = resources.displayMetrics.density
    private val card: View = activity.layoutInflater.inflate(R.layout.tour_card, this, false)
    private val title: TextView = card.findViewById(R.id.tour_title)
    private val text: TextView = card.findViewById(R.id.tour_text)
    private val count: TextView = card.findViewById(R.id.tour_count)
    private val back: View = card.findViewById(R.id.tour_back)
    private val next: TextView = card.findViewById(R.id.tour_next)

    private val shade = Paint().apply { color = Color.argb(SHADE, 0, 0, 0) }
    private val line = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 2 * density
        color = MaterialColors.getColor(card, RING)
    }
    private val dimmed = Path().apply { fillType = Path.FillType.EVEN_ODD }
    private val ring = RectF()
    private val room = RectF()
    private var at = 0

    private val before: View? = activity.currentFocus
    private val under = content.children.toList().map {
        Under(it, it.importantForAccessibility, (it as? ViewGroup)?.descendantFocusability)
    }
    private val onBack = object : OnBackPressedCallback(true) {
        override fun handleOnBackPressed() = close(skipped = true)
    }
    private var going = false
    private val gone = Runnable {
        going = false
        if (find(steps[at]) == null) leave()
    }

    private class Under(val view: View, val spoken: Int, val focusable: Int?)

    init {
        setWillNotDraw(false)
        isClickable = true // touches end here
        card.layoutParams = (card.layoutParams as LayoutParams).apply {
            gravity = Gravity.TOP or Gravity.START
        }
        addView(card)
        card.findViewById<View>(R.id.tour_skip).setOnClickListener { close(skipped = true) }
        back.setOnClickListener { go(at - 1) }
        next.setOnClickListener { go(at + 1) }
        text.accessibilityLiveRegion = ACCESSIBILITY_LIVE_REGION_POLITE
    }

    private fun open() {
        under.forEach {
            it.view.importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
            (it.view as? ViewGroup)?.descendantFocusability = FOCUS_BLOCK_DESCENDANTS
        }
        content.addView(this, LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT)
        activity.onBackPressedDispatcher.addCallback(onBack)
        viewTreeObserver.addOnPreDrawListener(this)
        go(0)
    }

    private fun go(to: Int) {
        if (to >= steps.size) {
            close(skipped = false)
            return
        }
        at = max(0, to)
        title.setText(steps[at].title)
        text.setText(steps[at].text)
        count.text = resources.getString(R.string.tour_count, at + 1, steps.size)
        back.isVisible = at > 0
        next.setText(if (at == steps.lastIndex) R.string.tour_done else R.string.tour_next)
        ring.setEmpty()
        card.isInvisible = true
        next.requestFocus()
        invalidate()
    }

    /** Before each frame: the control may have moved, grown or gone. */
    override fun onPreDraw(): Boolean {
        val control = find(steps[at])
        if (control == null) {
            if (!going) postDelayed(gone, GONE_MS)
            going = true
            return true
        }
        if (card.height == 0 || card.isLayoutRequested) return true
        val edge = EDGE * density
        val now = RectF(control).apply { inset(-edge, -edge) }
        val bars = ViewCompat.getRootWindowInsets(this)?.getInsets(
            WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
        )
        room.set(0f, 0f, width.toFloat(), height.toFloat())
        bars?.let {
            room.left += it.left
            room.top += it.top
            room.right -= it.right
            room.bottom -= it.bottom
        }
        val spot = FeatureTour.place(
            now,
            card.width.toFloat(),
            card.height.toFloat(),
            room,
            GAP * density
        )
        if (now == ring && card.x == spot.x && card.y == spot.y) return true
        ring.set(now)
        card.x = spot.x
        card.y = spot.y
        if (card.isInvisible) {
            card.isInvisible = false
            next.requestFocus()
        }
        invalidate()
        return true
    }

    override fun onDraw(canvas: Canvas) {
        val corner = CORNER * density
        dimmed.rewind()
        dimmed.fillType = Path.FillType.EVEN_ODD
        dimmed.addRect(0f, 0f, width.toFloat(), height.toFloat(), Path.Direction.CW)
        if (!ring.isEmpty) dimmed.addRoundRect(ring, corner, corner, Path.Direction.CW)
        canvas.drawPath(dimmed, shade)
        if (!ring.isEmpty) canvas.drawRoundRect(ring, corner, corner, line)
    }

    /** The remote and the keyboard stay among the label's own buttons. */
    override fun focusSearch(focused: View?, direction: Int): View? =
        FocusFinder.getInstance().findNextFocus(this, focused, direction) ?: focused

    /** Where a step's control is in this layer, or null while it is not on the screen. */
    private fun find(step: TourStep): Rect? = onScreen(step)?.apply {
        val mine = IntArray(2)
        getLocationInWindow(mine)
        offset(-mine[0], -mine[1])
    }

    private fun close(skipped: Boolean) {
        FeatureTour.close(part, skipped)
        leave()
    }

    /** Without an answer: it comes again next time. */
    private fun leave() {
        if (parent == null) return
        onBack.remove()
        viewTreeObserver.removeOnPreDrawListener(this)
        removeCallbacks(gone)
        under.forEach { was ->
            was.view.importantForAccessibility = was.spoken
            was.focusable?.let { (was.view as ViewGroup).descendantFocusability = it }
        }
        content.removeView(this)
        val last = before?.takeIf { it.isShown }
        if (last != null) last.requestFocus() else if (!isInTouchMode) content.requestFocus()
    }

    companion object {
        private val RING = com.google.android.material.R.attr.colorPrimary
        private const val SHADE = 166
        private const val EDGE = 4f
        private const val GAP = 12f
        private const val CORNER = 10f
        private const val GONE_MS = 600L

        private fun onScreen(step: TourStep): Rect? {
            val view = step.control()?.takeIf { it.isShown } ?: return null
            return Rect().takeIf { view.getGlobalVisibleRect(it) && !it.isEmpty }
        }

        fun isUp(activity: ComponentActivity) =
            activity.findViewById<ViewGroup>(android.R.id.content).children.any { it is TourLayer }

        /** Shows [part] when it is the one due; [all] are its steps. */
        fun offer(activity: ComponentActivity, part: TourPart, all: List<TourStep>) {
            if (FeatureTour.due() != part || isUp(activity)) return
            val steps = all.filter { onScreen(it) != null }
            val content = activity.findViewById<ViewGroup>(android.R.id.content)
            if (steps.isNotEmpty()) TourLayer(activity, part, steps, content).open()
        }
    }
}
