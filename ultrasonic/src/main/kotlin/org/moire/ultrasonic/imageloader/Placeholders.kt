/*
 * Placeholders.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.imageloader

import android.content.Context
import android.graphics.Bitmap
import android.graphics.drawable.BitmapDrawable
import android.graphics.drawable.Drawable
import androidx.annotation.DrawableRes
import androidx.appcompat.content.res.AppCompatResources
import androidx.collection.LruCache
import androidx.core.graphics.drawable.toBitmap
import org.moire.ultrasonic.util.UiUtil.themeColor

/**
 * What stands in for a small cover until it is there. These are vectors, and each view would draw
 * its own from scratch: a grid of new covers then keeps a slow GPU busy with nothing but these.
 */
object Placeholders {
    private const val SIDE_PX = 192
    private const val MOST = 6
    private val made = LruCache<String, Bitmap>(MOST)

    /** On the main thread, with the [context] of the view it is for: it follows the theme. */
    fun small(context: Context, @DrawableRes id: Int): Drawable? {
        val key = COLOURS.joinToString("|", "$id|") { "${context.themeColor(it)}" }
        val picture = made[key] ?: draw(context, id)?.also { made.put(key, it) } ?: return null
        return BitmapDrawable(context.resources, picture)
    }

    private fun draw(context: Context, id: Int): Bitmap? {
        val drawn = AppCompatResources.getDrawable(context, id)?.toBitmap(SIDE_PX, SIDE_PX)
        return drawn?.copy(Bitmap.Config.HARDWARE, false) ?: drawn
    }

    private val COLOURS = listOf(
        com.google.android.material.R.attr.colorSecondary,
        com.google.android.material.R.attr.colorOnSecondary,
        com.google.android.material.R.attr.colorOnSurface
    )
}
