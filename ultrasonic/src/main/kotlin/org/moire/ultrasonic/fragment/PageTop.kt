/*
 * PageTop.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.res.ColorStateList
import android.view.View
import androidx.core.graphics.ColorUtils
import androidx.core.view.children
import androidx.fragment.app.Fragment
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.R as MaterialR
import com.google.android.material.button.MaterialButton
import com.google.android.material.color.MaterialColors
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.CoverColour
import org.moire.ultrasonic.util.UiMode
import org.moire.ultrasonic.util.UiModes

/**
 * A page that opens with a [PageHeader]: the colour behind it scrolls along with the list, and
 * the toolbar shows the title only once the one in the header is gone.
 */
class PageTop(
    private val fragment: Fragment,
    private val list: RecyclerView,
    imageLoaderProvider: ImageLoaderProvider
) {
    private val colour = PageColour(fragment, imageLoaderProvider, ::colourButtons)
    private var buttons: CoverColour.Accent? = null
    private var header: PageHeader? = null
    private var titleShown: Boolean? = null

    init {
        list.addOnScrollListener(object : RecyclerView.OnScrollListener() {
            override fun onScrolled(recyclerView: RecyclerView, dx: Int, dy: Int) = update()
        })
        // The header can come after its colour, or come back from outside the screen.
        list.addOnChildAttachStateChangeListener(
            object : RecyclerView.OnChildAttachStateChangeListener {
                override fun onChildViewAttachedToWindow(view: View) = tint(view)

                override fun onChildViewDetachedFromWindow(view: View) = Unit
            }
        )
    }

    fun show(new: PageHeader) {
        val old = header
        header = new
        titleShown = null
        update()
        val sameCover = old != null && old.artistCover == new.artistCover &&
            old.entry?.coverArt == new.entry?.coverArt
        if (sameCover) return
        if (new.artistCover != null) {
            colour.followArtist(new.artistCover, new.title)
        } else if (new.entry != null) {
            colour.follow(new.entry)
        }
    }

    /** Complex mode: Play and Shuffle take the cover's colour, like the player's button. */
    private fun colourButtons(cover: Int) {
        if (UiModes.current != UiMode.COMPLEX) return
        val surface = MaterialColors.getColor(list, MaterialR.attr.colorSurface)
        buttons = CoverColour.accent(cover, dark = !MaterialColors.isColorLight(surface))
        list.children.forEach(::tint)
    }

    private fun tint(row: View) {
        val look = buttons ?: return
        val play = row.findViewById<MaterialButton>(R.id.header_play) ?: return
        play.backgroundTintList = ColorStateList.valueOf(look.accent)
        play.iconTint = ColorStateList.valueOf(look.onAccent)
        play.setTextColor(look.onAccent)
        row.findViewById<MaterialButton>(R.id.header_shuffle).backgroundTintList =
            ColorStateList.valueOf(ColorUtils.setAlphaComponent(look.accent, SECOND_BUTTON))
    }

    private fun update() {
        val title = header?.title ?: return
        val first = (list.layoutManager as LinearLayoutManager).findFirstVisibleItemPosition()
        val top = list.getChildAt(0)
        val offset = if (first > 0 || top == null) {
            if (first > 0) FAR else 0
        } else {
            list.paddingTop - top.top
        }
        colour.backdrop?.moveUp(offset)
        val show = first > 0 || (top != null && offset > top.height * TITLE_GONE)
        if (show == titleShown) return
        titleShown = show
        FragmentTitle.setTitle(fragment, if (show) title else "")
    }

    private companion object {
        // Beyond any screen: the header is out of view.
        const val FAR = 10_000
        const val SECOND_BUTTON = 0x38
        const val TITLE_GONE = 0.7f
    }
}
