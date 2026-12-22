/*
 * FilterButtonBar.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.content.Context
import android.util.AttributeSet
import android.view.Gravity
import android.view.LayoutInflater
import android.view.Menu
import android.widget.LinearLayout
import android.widget.PopupMenu
import androidx.core.view.isVisible
import com.google.android.material.button.MaterialButton
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.LayoutType

/** The line above a list with its sort order and the switch between rows and covers. */
class FilterButtonBar(context: Context, attrs: AttributeSet?) : LinearLayout(context, attrs) {
    private var orderChangedListener: ((SortOrder) -> Unit)? = null
    private var layoutTypeChangedListener: ((LayoutType) -> Unit)? = null
    private var layoutType: LayoutType = LayoutType.LIST
    private var orders: List<SortOrder> = emptyList()
    private val sortButton: MaterialButton
    private val viewToggle: MaterialButton

    init {
        orientation = HORIZONTAL
        gravity = Gravity.CENTER_VERTICAL
        LayoutInflater.from(context).inflate(R.layout.filter_button_bar, this)
        sortButton = findViewById(R.id.sort_order_button)
        viewToggle = findViewById(R.id.view_toggle_button)
        sortButton.setOnClickListener { chooseOrder() }
        viewToggle.setOnClickListener {
            setLayoutType(other(layoutType))
            layoutTypeChangedListener?.invoke(layoutType)
        }
    }

    /** Shows what the list supports, sorted by [currentSortOrder] or else its first order. */
    fun configureWithCapabilities(caps: ViewCapabilities, currentSortOrder: SortOrder? = null) {
        orders = caps.supportedSortOrders
        viewToggle.isVisible = caps.supportsGrid
        sortButton.isVisible = orders.isNotEmpty()
        val selected = currentSortOrder?.takeIf { it in orders } ?: orders.firstOrNull() ?: return
        sortButton.setText(getStringForSortOrder(selected))
    }

    fun setOnLayoutTypeChangedListener(callback: (LayoutType) -> Unit) {
        layoutTypeChangedListener = callback
    }

    fun setOnOrderChangedListener(callback: (SortOrder) -> Unit) {
        orderChangedListener = callback
    }

    /** The button shows what a tap switches to. */
    fun setLayoutType(newType: LayoutType) {
        layoutType = newType
        val toCovers = other(newType) == LayoutType.COVER
        viewToggle.setIconResource(
            if (toCovers) R.drawable.ic_baseline_view_grid else R.drawable.ic_baseline_view_list
        )
        viewToggle.contentDescription =
            context.getString(if (toCovers) R.string.grid_view else R.string.list_view)
    }

    private fun chooseOrder() {
        val popup = PopupMenu(context, sortButton)
        orders.forEachIndexed { i, order ->
            popup.menu.add(Menu.NONE, i, i, getStringForSortOrder(order))
        }
        popup.setOnMenuItemClickListener {
            val order = orders[it.itemId]
            sortButton.setText(getStringForSortOrder(order))
            orderChangedListener?.invoke(order)
            true
        }
        popup.show()
    }

    private fun other(type: LayoutType) =
        if (type == LayoutType.LIST) LayoutType.COVER else LayoutType.LIST

    private fun getStringForSortOrder(sortOrder: SortOrder): Int = when (sortOrder) {
        SortOrder.RANDOM -> R.string.main_albums_random
        SortOrder.NEWEST -> R.string.main_albums_newest
        SortOrder.HIGHEST -> R.string.main_albums_highest
        SortOrder.FREQUENT -> R.string.main_albums_frequent
        SortOrder.RECENT -> R.string.main_albums_recent
        SortOrder.BY_NAME -> R.string.main_albums_alphaByName
        SortOrder.BY_ARTIST -> R.string.main_albums_alphaByArtist
        SortOrder.BY_GENRE -> R.string.main_albums_byGenre
        SortOrder.STARRED -> R.string.main_albums_starred
        SortOrder.BY_YEAR -> R.string.main_albums_by_year
    }
}

/**
 * ViewCapabilities defines which layout and sort orders a view can support
 *
 * @property supportsGrid
 * @property supportedSortOrders
 */
data class ViewCapabilities(
    val supportsGrid: Boolean = false,
    val supportedSortOrders: List<SortOrder>
)

val EMPTY_CAPABILITIES = ViewCapabilities(
    supportsGrid = false,
    supportedSortOrders = listOf()
)
