/*
 * ListLookMenu.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import androidx.core.view.MenuProvider
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.LayoutType
import org.moire.ultrasonic.view.SortOrder
import org.moire.ultrasonic.view.title

/** A list's toolbar button for its order, where it has more than one, and for rows or covers. */
class ListLookMenu(
    private val order: () -> SortOrder? = { null },
    private val orders: List<SortOrder> = emptyList(),
    private val look: () -> LayoutType,
    private val onOrder: (SortOrder) -> Unit = {},
    private val onLook: (LayoutType) -> Unit
) : MenuProvider {
    override fun onCreateMenu(menu: Menu, menuInflater: MenuInflater) {
        val sorts = orders.isNotEmpty()
        val choices = menu.addSubMenu(if (sorts) R.string.library_sort else R.string.view_title)
        choices.item.setIcon(if (sorts) R.drawable.ic_sort else R.drawable.ic_baseline_view_grid)
            .setShowAsAction(MenuItem.SHOW_AS_ACTION_ALWAYS)
        orders.forEach { sort ->
            choices.add(ORDERS, sort.ordinal, Menu.NONE, sort.title)
                .setChecked(sort == order())
        }
        choices.setGroupCheckable(ORDERS, true, true)
        LayoutType.entries.forEach { type ->
            val title = if (type == LayoutType.COVER) R.string.grid_view else R.string.list_view
            choices.add(LOOKS, type.ordinal, Menu.NONE, title).setChecked(type == look())
        }
        choices.setGroupCheckable(LOOKS, true, true)
        choices.setGroupDividerEnabled(true)
    }

    override fun onMenuItemSelected(menuItem: MenuItem): Boolean {
        when (menuItem.groupId) {
            ORDERS -> onOrder(SortOrder.entries[menuItem.itemId])
            LOOKS -> onLook(LayoutType.entries[menuItem.itemId])
            else -> return false
        }
        return true
    }

    private companion object {
        const val ORDERS = 71
        const val LOOKS = 72
    }
}
