/*
 * PageMotion.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.os.Bundle
import android.view.View
import android.view.animation.DecelerateInterpolator
import androidx.core.view.doOnPreDraw
import androidx.fragment.app.Fragment
import androidx.fragment.app.FragmentManager
import org.moire.ultrasonic.util.PowerProfiles

/**
 * How a page comes in, as in the Disc UI guide: one that opens rises, one that is gone back to
 * sinks, and what lies beside another, such as a tab, comes from its side. Only the new page
 * moves and the old one is gone by then, so a weak phone draws one page at a time. Simple, and a
 * phone that saves power, only fade it in, and faster.
 */
class PageMotion : FragmentManager.FragmentLifecycleCallbacks() {
    enum class From(val x: Int, val y: Int) { LEFT(-1, 0), RIGHT(1, 0), BELOW(0, 1), ABOVE(0, -1) }

    /** Where the next page comes from; null for no motion. */
    var from: From? = null

    override fun onFragmentViewCreated(
        fm: FragmentManager,
        f: Fragment,
        v: View,
        savedInstanceState: Bundle?
    ) {
        from?.let { enter(v, it) }
        from = null
    }

    companion object {
        private const val SLIDE_DP = 16
        private const val SLIDE_MS = 180L
        private const val FADE_MS = 100L

        /** Which side something at [place] comes from when [now] is left for it. */
        fun side(now: Int, place: Int) = when {
            now == place -> null
            place > now -> From.RIGHT
            else -> From.LEFT
        }

        fun enter(page: View, from: From) {
            val slides = PowerProfiles.ui().animations
            page.alpha = 0f
            if (slides) {
                val way = SLIDE_DP * page.resources.displayMetrics.density
                page.translationX = from.x * way
                page.translationY = from.y * way
            }
            // Its first layout takes the longest; the motion starts after that and not during it.
            page.doOnPreDraw {
                page.animate().alpha(1f).translationX(0f).translationY(0f)
                    .setDuration(if (slides) SLIDE_MS else FADE_MS)
                    .setInterpolator(DecelerateInterpolator())
                    .withLayer()
                    // The A11 can leave the old toolbar on the screen until something else moves.
                    .withEndAction { page.rootView.invalidate() }
            }
        }
    }
}
