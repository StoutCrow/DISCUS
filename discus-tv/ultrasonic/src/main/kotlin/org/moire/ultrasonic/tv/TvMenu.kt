/*
 * TvMenu.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.widget.ArrayAdapter
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.R

/** A menu over the page, in words large enough for the sofa. */
fun TvScreen.menu(title: String?, actions: List<Pair<String, () -> Unit>>) {
    val rows = ArrayAdapter(host, R.layout.tv_menu_item, actions.map { it.first })
    MaterialAlertDialogBuilder(host)
        .setTitle(title)
        .setAdapter(rows) { _, which -> actions[which].second() }
        .show()
}
