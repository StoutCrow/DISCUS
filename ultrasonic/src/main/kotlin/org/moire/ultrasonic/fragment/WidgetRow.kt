/*
 * WidgetRow.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import androidx.preference.Preference
import androidx.preference.PreferenceFragmentCompat
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.WidgetSettingsActivity
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider
import org.moire.ultrasonic.provider.WidgetPainter
import org.moire.ultrasonic.provider.WidgetShape
import org.moire.ultrasonic.provider.WidgetStore

/** The settings row that opens the settings of a widget, or helps to place the first one. */
class WidgetRow(private val page: PreferenceFragmentCompat) {
    fun setUp() {
        val row = page.findPreference<Preference>("widgets") ?: return
        val context = page.requireContext()
        val count = WidgetStore.ids(context).size
        row.summary = when (count) {
            0 -> context.getString(R.string.widget_row_none)
            1 -> context.getString(R.string.widget_row_one)
            else -> context.getString(R.string.widget_row_some, count)
        }
        row.setOnPreferenceClickListener {
            open(context)
            true
        }
    }

    private fun open(context: Context) {
        val ids = WidgetStore.ids(context)
        when (ids.size) {
            0 -> place(context)
            1 -> WidgetSettingsActivity.open(context, ids.single())
            else -> pick(context, ids)
        }
    }

    private fun place(context: Context) {
        val manager = AppWidgetManager.getInstance(context)
        val widget = ComponentName(context, UltrasonicAppWidgetProvider::class.java)
        if (manager.isRequestPinAppWidgetSupported &&
            manager.requestPinAppWidget(widget, null, null)
        ) {
            return
        }
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.widget_row)
            .setMessage(R.string.widget_pin_none)
            .setPositiveButton(R.string.common_ok, null)
            .show()
    }

    private fun pick(context: Context, ids: IntArray) {
        val manager = AppWidgetManager.getInstance(context)
        val names = ids.mapIndexed { index, id ->
            val size = WidgetPainter.sizesOf(manager.getAppWidgetOptions(id)).first
            val shape = when (WidgetShape.of(size.width, size.height)) {
                WidgetShape.ROW -> R.string.widget_shape_row
                WidgetShape.CARD -> R.string.widget_shape_card
                WidgetShape.SQUARE -> R.string.widget_shape_square
            }
            context.getString(R.string.widget_numbered, index + 1, context.getString(shape))
        }
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.widget_row)
            .setItems(names.toTypedArray()) { _, which ->
                WidgetSettingsActivity.open(context, ids[which])
            }
            .show()
    }
}
