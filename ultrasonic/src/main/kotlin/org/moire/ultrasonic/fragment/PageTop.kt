/*
 * PageTop.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import androidx.fragment.app.Fragment
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.subsonic.ImageLoaderProvider

/**
 * A page that opens with a [PageHeader]: the colour behind it scrolls along with the list, and
 * the toolbar shows the title only once the one in the header is gone.
 */
class PageTop(
    private val fragment: Fragment,
    private val list: RecyclerView,
    imageLoaderProvider: ImageLoaderProvider
) {
    private val colour = PageColour(fragment, imageLoaderProvider)
    private var header: PageHeader? = null
    private var titleShown: Boolean? = null

    init {
        list.addOnScrollListener(object : RecyclerView.OnScrollListener() {
            override fun onScrolled(recyclerView: RecyclerView, dx: Int, dy: Int) = update()
        })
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
        const val TITLE_GONE = 0.7f
    }
}
