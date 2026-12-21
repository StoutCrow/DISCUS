/*
 * LibraryLayout.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/** The Library home's rows as the user arranged them (Edit on the Library home). */
object LibraryLayout {
    /** Row names in the user's order, comma separated; empty means the default order. */
    var order by StringSetting("library_row_order", "")

    /** Row names the user turned off, comma separated. */
    var hidden by StringSetting("library_rows_hidden", "")
}
