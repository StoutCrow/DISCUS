/*
 * ViewType.kt
 * Copyright (C) 2009-2022 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import androidx.annotation.StringRes
import org.moire.ultrasonic.R

/** How albums and artists are shown: as rows, or side by side as covers or as discs. */
enum class LayoutType(val value: Int, @param:StringRes val title: Int) {
    COVER(1, R.string.grid_view),
    RECORD(2, R.string.view_records),
    CD(3, R.string.view_cds),
    TAPE(4, R.string.view_tapes),
    LIST(0, R.string.list_view);

    val isDisc get() = this != LIST && this != COVER

    companion object {
        private val map = values().associateBy { it.value }
        fun from(value: Int): LayoutType {
            // Default to list if unmappable
            return map[value] ?: LIST
        }
    }
}
