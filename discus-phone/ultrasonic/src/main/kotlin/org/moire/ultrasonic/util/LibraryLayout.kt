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

    /** The same for the Collection. */
    var openShelf by StringSetting("collection_open_list", "")

    /** Whether albums are shown as covers or as rows, wherever they are. */
    var albumLook: LayoutType
        get() = LayoutType.from(look)
        set(value) {
            look = value.value
        }

    /** The same for artists: pictures in Complex and rows in Simple until it is chosen. */
    var artistLook: LayoutType
        get() = when {
            artists >= 0 -> LayoutType.from(artists)
            UiModes.profile.animations -> LayoutType.COVER
            else -> LayoutType.LIST
        }
        set(value) {
            artists = value.value
        }

    private var artists by IntSetting("library_artist_look", -1)
    private var look by IntSetting("library_album_look", LayoutType.COVER.value)
}
