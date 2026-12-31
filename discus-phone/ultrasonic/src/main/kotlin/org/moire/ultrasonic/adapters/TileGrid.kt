/*
 * TileGrid.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.content.Context
import android.graphics.Rect
import android.view.View
import androidx.recyclerview.widget.GridLayoutManager
import androidx.recyclerview.widget.RecyclerView

/**
 * Tiles side by side in a list whose other rows go from edge to edge. With their own margin the
 * tiles keep the page's 16dp at the sides, and all of them stay equally wide.
 */
class TileGrid(
    private val columns: Int,
    density: Float,
    /** With the margin or padding a tile has itself, this makes the 16dp of the page. */
    edgeDp: Int = EDGE_DP
) : RecyclerView.ItemDecoration() {
    private val edge = (edgeDp * density).toInt()

    override fun getItemOffsets(
        outRect: Rect,
        view: View,
        parent: RecyclerView,
        state: RecyclerView.State
    ) {
        val place = view.layoutParams as GridLayoutManager.LayoutParams
        if (place.spanSize == columns) return
        val each = 2 * edge / columns
        outRect.left = edge - place.spanIndex * each
        outRect.right = each - outRect.left
    }

    companion object {
        private const val EDGE_DP = 12

        fun manager(context: Context, columns: Int, isTile: (Int) -> Boolean) =
            GridLayoutManager(context, columns).apply {
                spanSizeLookup = object : GridLayoutManager.SpanSizeLookup() {
                    override fun getSpanSize(position: Int) = if (isTile(position)) 1 else columns
                }
            }
    }
}
