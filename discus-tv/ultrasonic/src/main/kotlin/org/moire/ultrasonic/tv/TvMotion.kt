/*
 * TvMotion.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.graphics.Rect
import android.view.View
import android.view.ViewGroup
import android.view.animation.AccelerateInterpolator
import android.widget.ImageView
import androidx.core.view.doOnPreDraw

/** How one page becomes the next. With Android's animations off, all of it happens at once. */
object TvMotion {
    private const val PAGE_MS = 180L
    const val FADE_MS = 160L
    private const val GROW_MS = 280L
    private const val FLY_MS = 260L
    private const val FLY_LIFT_DP = 88
    private const val FLY_SCALE = 1.22f
    private const val RISE_DP = 16

    fun enter(page: View) {
        if (!TvStyleSettings.moves) {
            page.translationY = 0f
            page.alpha = 0f
            page.animate().alpha(1f).setDuration(FADE_MS).start()
            return
        }
        page.alpha = 0f
        page.translationY = RISE_DP * page.resources.displayMetrics.density
        page.animate().alpha(1f).translationY(0f).setDuration(PAGE_MS).start()
    }

    /** Where [view] is on the screen. */
    fun place(view: View): Rect {
        val at = IntArray(2)
        view.getLocationOnScreen(at)
        return Rect(at[0], at[1], at[0] + view.width, at[1] + view.height)
    }

    /** The picture of [source] moves from [from], where it was, to [target], over everything. */
    fun grow(root: ViewGroup, source: ImageView, from: Rect, target: ImageView) {
        if (!TvStyleSettings.moves) return
        val picture = source.drawable?.constantState?.newDrawable() ?: return
        target.alpha = 0f
        target.doOnPreDraw {
            val goal = place(target)
            if (goal.isEmpty || from.isEmpty) {
                target.alpha = 1f
                return@doOnPreDraw
            }
            // The page is still on its way up; the picture lands where it comes to rest.
            goal.offset(0, -(RISE_DP * root.resources.displayMetrics.density).toInt())
            val here = place(root)
            val moving = ImageView(root.context).apply {
                scaleType = ImageView.ScaleType.CENTER_CROP
                setImageDrawable(picture)
                layout(0, 0, goal.width(), goal.height())
                pivotX = 0f
                pivotY = 0f
                scaleX = from.width().toFloat() / goal.width()
                scaleY = from.height().toFloat() / goal.height()
                translationX = (from.left - here.left).toFloat()
                translationY = (from.top - here.top).toFloat()
            }
            root.overlay.add(moving)
            moving.animate().scaleX(1f).scaleY(1f)
                .translationX((goal.left - here.left).toFloat())
                .translationY((goal.top - here.top).toFloat())
                .setDuration(GROW_MS)
                .withEndAction {
                    root.overlay.remove(moving)
                    target.alpha = 1f
                }
                .start()
        }
    }

    /** Lifts [view] off the shelf and flies it into playback, then restores it for Back nav. */
    fun flyOff(view: View, onEnd: () -> Unit) {
        if (!TvStyleSettings.moves) return onEnd()
        val focused = view.isFocused
        val baseScaleX = if (focused) view.scaleX else 1f
        val baseScaleY = if (focused) view.scaleY else 1f
        val baseTy = if (focused) view.translationY else 0f
        val lift = FLY_LIFT_DP * view.resources.displayMetrics.density
        view.animate().cancel()
        view.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        view.animate()
            .translationY(baseTy - lift)
            .scaleX(baseScaleX * FLY_SCALE)
            .scaleY(baseScaleY * FLY_SCALE)
            .alpha(0f)
            .setDuration(FLY_MS)
            .setInterpolator(AccelerateInterpolator(1.5f))
            .withEndAction {
                view.setLayerType(View.LAYER_TYPE_NONE, null)
                onEnd()
                view.alpha = 1f
                view.scaleX = if (view.isFocused) baseScaleX else 1f
                view.scaleY = if (view.isFocused) baseScaleY else 1f
                view.translationY = if (view.isFocused) baseTy else 0f
            }
            .start()
    }
}
