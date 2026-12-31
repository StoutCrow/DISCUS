/*
 * TvContent.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.content.Context
import android.graphics.Rect
import android.util.AttributeSet
import android.view.FocusFinder
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import androidx.core.view.children
import org.moire.ultrasonic.R

/**
 * The screens beside the side menu. Up and down stay among them: only Left leads to the menu,
 * also from a row with nothing below it on screen.
 */
class TvContent @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) :
    FrameLayout(context, attrs) {

    override fun focusSearch(focused: View?, direction: Int): View? {
        if (direction == View.FOCUS_UP || direction == View.FOCUS_DOWN) {
            return FocusFinder.getInstance().findNextFocus(this, focused, direction) ?: focused
        }
        val found = super.focusSearch(focused, direction)
        // Right of the last one in a row there is nothing, not something in another row.
        if (direction == View.FOCUS_RIGHT && !beside(focused, found)) return focused
        // Leaving for the side menu lands on the place you are in.
        val menu = found?.parent as? ViewGroup
        return menu?.takeIf { it.id == R.id.tv_rail }?.children?.firstOrNull { it.isActivated }
            ?: found
    }

    /** Whether both stand in the same row. */
    private fun beside(one: View?, other: View?): Boolean {
        val here = Rect()
        val there = Rect()
        if (one?.getGlobalVisibleRect(here) != true) return true
        if (other?.getGlobalVisibleRect(there) != true) return true
        return here.top < there.bottom && there.top < here.bottom
    }
}
