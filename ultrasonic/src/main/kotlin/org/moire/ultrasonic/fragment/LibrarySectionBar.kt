/*
 * LibrarySectionBar.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.view.LayoutInflater
import android.view.View
import android.widget.HorizontalScrollView
import androidx.core.view.children
import androidx.core.view.isVisible
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.LibraryLayout

/**
 * The chips above the main Library lists: one tap goes from Artists to Albums, Songs, Genres or
 * Starred. They follow the order and the hidden rows the user chose on the Library home.
 */
class LibrarySectionBar(
    private val bar: HorizontalScrollView,
    private val onOpen: (LibraryTab) -> Unit
) {
    private val group: ChipGroup = bar.findViewById(R.id.section_chips)

    /** Shows the chips with [current] chosen, or no chips when a screen is not a main list. */
    fun show(current: LibraryTab?) {
        bar.isVisible = current != null
        if (current == null) return
        val tabs = LibraryTab.arranged(LibraryLayout.order, LibraryLayout.hidden, emptySet())
            .filter { it.main }
        if (group.children.map { it.tag }.toList() != tabs) fill(tabs)
        group.children.forEach { (it as Chip).isChecked = it.tag == current }
        group.children.find { it.tag == current }?.let(::reveal)
    }

    private fun fill(tabs: List<LibraryTab>) {
        group.removeAllViews()
        val inflater = LayoutInflater.from(bar.context)
        tabs.forEach { tab ->
            val chip = inflater.inflate(R.layout.library_section_chip, group, false) as Chip
            chip.id = View.generateViewId()
            chip.tag = tab
            chip.setText(tab.title)
            chip.setOnClickListener {
                // The chip follows the screen, not the tap: show() checks it on arrival.
                val here = chip.isChecked
                chip.isChecked = !here
                if (here) onOpen(tab)
            }
            group.addView(chip)
        }
    }

    /** Scrolls the chosen chip fully into view, with some of its neighbour showing. */
    private fun reveal(chip: View) = bar.post {
        val margin = bar.width / NEIGHBOUR_PART
        when {
            chip.left - margin < bar.scrollX -> bar.smoothScrollTo(chip.left - margin, 0)

            chip.right + margin > bar.scrollX + bar.width ->
                bar.smoothScrollTo(chip.right + margin - bar.width, 0)
        }
    }

    private companion object {
        const val NEIGHBOUR_PART = 6
    }
}
