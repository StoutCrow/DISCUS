/*
 * LibraryTile.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.content.res.Resources
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import androidx.annotation.DrawableRes
import androidx.core.view.isVisible
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.imageloader.ImageLoader

/** One tile of the Library screens (library_tile.xml). */
class LibraryTile(val view: View) {
    private val picture: View = view.findViewById(R.id.tile_picture)
    private val icon: ImageView = view.findViewById(R.id.tile_icon)
    private val cover: ImageView = view.findViewById(R.id.tile_cover)
    private val title: TextView = view.findViewById(R.id.tile_title)

    /** Shows the name and the icon; without an icon the name stands alone until [showCover]. */
    fun show(name: String?, @DrawableRes iconRes: Int = 0) {
        title.text = name
        icon.setImageResource(iconRes)
        picture.isVisible = iconRes != 0
        cover.isVisible = false
    }

    /** Puts the cover of [entry] over the icon. */
    fun showCover(imageLoader: ImageLoader, entry: MusicDirectory.Child?) {
        picture.isVisible = true
        cover.isVisible = true
        imageLoader.loadImage(
            cover,
            entry,
            false,
            0,
            R.drawable.unknown_album,
            decodeCap = (COVER_DP * view.resources.displayMetrics.density).toInt()
        )
    }

    companion object {
        private const val COVER_DP = 60
        private const val COLUMN_DP = 200
        private const val MOST_COLUMNS = 4

        /** How many tiles fit side by side: two upright, more when the phone lies down. */
        fun columns(resources: Resources): Int =
            (resources.configuration.screenWidthDp / COLUMN_DP).coerceIn(2, MOST_COLUMNS)

        fun create(parent: ViewGroup) = LibraryTile(
            LayoutInflater.from(parent.context).inflate(R.layout.library_tile, parent, false)
        )

        /** Lays [tiles] out in rows of [columns]; a last row that is not full is stretched. */
        fun arrange(container: LinearLayout, tiles: List<LibraryTile>, columns: Int) {
            container.removeAllViews()
            tiles.chunked(columns).forEach { row ->
                val line = LinearLayout(container.context)
                row.forEach { tile ->
                    val old = tile.view.layoutParams as ViewGroup.MarginLayoutParams
                    line.addView(
                        tile.view,
                        LinearLayout.LayoutParams(0, old.height, 1f).apply {
                            setMargins(
                                old.leftMargin,
                                old.topMargin,
                                old.rightMargin,
                                old.bottomMargin
                            )
                        }
                    )
                }
                container.addView(line)
            }
        }
    }
}
