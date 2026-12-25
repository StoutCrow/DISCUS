/*
 * LibraryLayout.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/** The Library's lists and Home's other rows as the user arranged them (Edit on Home). */
object LibraryLayout {
    /** Row names in the user's order, comma separated; empty means the default order. */
    var order by StringSetting("library_row_order", "")

    /** Row names the user turned off, comma separated. */
    var hidden by StringSetting("library_rows_hidden", "")

    /** The name of the list the Library showed last. */
    var open by StringSetting("library_open_list", "")

    /** Whether the Library shows albums as covers or as rows. */
    var albumLook: LayoutType
        get() = LayoutType.from(look)
        set(value) {
            look = value.value
        }

    private var look by IntSetting("library_album_look", LayoutType.COVER.value)
}
