/*
 * ListTabs.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import androidx.annotation.StringRes
import com.google.android.material.tabs.TabLayout

/** Fills the tabs over a list; [onChoice] hears the place of the one the user goes to. */
internal fun TabLayout.offer(
    @StringRes names: List<Int>,
    chosen: Int,
    onChoice: (Int) -> Unit,
    onAgain: () -> Unit = {}
) {
    names.forEachIndexed { place, name -> addTab(newTab().setText(name), place == chosen) }
    addOnTabSelectedListener(object : TabLayout.OnTabSelectedListener {
        override fun onTabSelected(tab: TabLayout.Tab) = onChoice(tab.position)
        override fun onTabUnselected(tab: TabLayout.Tab) = Unit
        override fun onTabReselected(tab: TabLayout.Tab) = onAgain()
    })
}
