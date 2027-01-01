package org.moire.ultrasonic.adapters

import android.app.Activity
import android.graphics.Canvas
import android.graphics.Paint
import android.view.HapticFeedbackConstants
import android.view.View
import androidx.core.content.ContextCompat
import com.google.android.material.color.MaterialColors
import com.google.android.material.snackbar.Snackbar
import kotlin.math.abs
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.GestureSettings
import org.moire.ultrasonic.util.SwipeAction

/** Keeps a snackbar (and its Undo) clear of the bottom tabs when they are showing. */
fun Snackbar.aboveBottomBar(activity: Activity): Snackbar = apply {
    activity.findViewById<View>(R.id.bottom_bar)?.takeIf { it.isShown }?.let { anchorView = it }
}

/**
 * What a song row shows while it is swiped: a coloured background with the icon of the action
 * set for that direction, and one haptic tick when the swipe passes the threshold.
 */
class SwipeQueueDecor(view: View) {
    private val density = view.resources.displayMetrics.density
    private val iconSize = (ICON_DP * density).toInt()
    private val iconMargin = (ICON_MARGIN_DP * density).toInt()
    private val paint = Paint()
    private var pastThreshold = false

    private val nextColor = color(view, com.google.android.material.R.attr.colorPrimaryContainer)
    private val lastColor = color(view, com.google.android.material.R.attr.colorSecondaryContainer)
    private val nextIcon = icon(view, R.drawable.ic_play_next, nextColorOn(view))
    private val lastIcon = icon(view, R.drawable.ic_play_last, lastColorOn(view))

    private val starColor = color(view, com.google.android.material.R.attr.colorTertiaryContainer)
    private val starIcon = icon(
        view,
        R.drawable.rating_star_full,
        color(view, com.google.android.material.R.attr.colorOnTertiaryContainer)
    )

    private fun nextColorOn(view: View) =
        color(view, com.google.android.material.R.attr.colorOnPrimaryContainer)

    private fun lastColorOn(view: View) =
        color(view, com.google.android.material.R.attr.colorOnSecondaryContainer)

    private fun color(view: View, attr: Int) = MaterialColors.getColor(view, attr)

    private fun icon(view: View, res: Int, tint: Int) =
        ContextCompat.getDrawable(view.context, res)!!.mutate().also { it.setTint(tint) }

    fun draw(canvas: Canvas, row: View, dX: Float, isActive: Boolean) {
        val toRight = dX > 0
        val action = if (toRight) GestureSettings.songRight else GestureSettings.songLeft
        paint.color = when (action) {
            SwipeAction.PLAY_NEXT -> nextColor
            SwipeAction.STAR -> starColor
            else -> lastColor
        }
        if (toRight) {
            canvas.drawRect(
                row.left.toFloat(),
                row.top.toFloat(),
                row.left + dX,
                row.bottom.toFloat(),
                paint
            )
        } else {
            canvas.drawRect(
                row.right + dX,
                row.top.toFloat(),
                row.right.toFloat(),
                row.bottom.toFloat(),
                paint
            )
        }
        if (abs(dX) >= iconSize + iconMargin) {
            val icon = when (action) {
                SwipeAction.PLAY_NEXT -> nextIcon
                SwipeAction.STAR -> starIcon
                else -> lastIcon
            }
            val top = row.top + (row.height - iconSize) / 2
            val left = if (toRight) row.left + iconMargin else row.right - iconMargin - iconSize
            icon.setBounds(left, top, left + iconSize, top + iconSize)
            icon.draw(canvas)
        }
        val past = abs(dX) >= row.width * THRESHOLD
        if (isActive && past && !pastThreshold) {
            row.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
        }
        pastThreshold = past
    }

    fun reset() {
        pastThreshold = false
    }

    companion object {
        /** Share of the row width that has to be swiped to trigger the action. */
        const val THRESHOLD = 0.3f
        private const val ICON_DP = 24
        private const val ICON_MARGIN_DP = 20
    }
}
