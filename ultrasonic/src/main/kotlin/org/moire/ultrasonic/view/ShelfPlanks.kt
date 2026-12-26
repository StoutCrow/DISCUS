/*
 * ShelfPlanks.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.graphics.Canvas
import android.graphics.Paint
import android.view.View
import androidx.core.view.children
import androidx.recyclerview.widget.RecyclerView
import org.moire.ultrasonic.R

/** A plank from edge to edge under each row of cases. */
class ShelfPlanks(private val density: Float) : RecyclerView.ItemDecoration() {
    private val paint = Paint()

    override fun onDraw(c: Canvas, parent: RecyclerView, state: RecyclerView.State) {
        var last = Float.NaN
        parent.children.forEach { row ->
            val picture = row.findViewById<View>(R.id.shelf_picture) ?: return@forEach
            val top = row.y + picture.bottom
            if (top == last) return@forEach
            last = top
            val wide = parent.width.toFloat()
            paint.color = WOOD
            c.drawRect(0f, top, wide, top + PLANK_DP * density, paint)
            paint.color = LIGHT
            c.drawRect(0f, top, wide, top + density, paint)
        }
    }

    private companion object {
        const val PLANK_DP = 8
        const val WOOD = 0xFF6B4B30.toInt()
        const val LIGHT = 0xFF8A6644.toInt()
    }
}
