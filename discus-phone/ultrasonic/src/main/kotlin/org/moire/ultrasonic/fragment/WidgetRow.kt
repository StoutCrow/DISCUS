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
import org.moire.ultrasonic.provider.WidgetKind

/** The settings row that lists the widgets on the home screen, and helps to place more. */
class WidgetRow(private val page: PreferenceFragmentCompat) {
    fun setUp() {
        val row = page.findPreference<Preference>("widgets") ?: return
        val context = page.requireContext()
        val count = WidgetKind.all(context).size
        row.summary = when (count) {
            0 -> context.getString(R.string.widget_row_none)
            else -> context.getString(R.string.widget_row_some, count)
        }
        row.setOnPreferenceClickListener {
            open(context)
            true
        }
    }

    private fun open(context: Context) {
        val placed = WidgetKind.all(context)
        if (placed.isEmpty()) return add(context)
        val names = placed.mapIndexed { index, (kind, _) ->
            context.getString(R.string.widget_numbered, index + 1, context.getString(kind.title))
        }
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.widget_row)
            .setItems(names.toTypedArray()) { _, which ->
                WidgetSettingsActivity.open(context, placed[which].second)
            }
            .setNeutralButton(R.string.widget_add) { _, _ -> add(context) }
            .show()
    }

    private fun add(context: Context) {
        val names = WidgetKind.entries.map { context.getString(it.title) }
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.widget_add)
            .setItems(names.toTypedArray()) { _, which ->
                place(context, WidgetKind.entries[which])
            }
            .show()
    }

    private fun place(context: Context, kind: WidgetKind) {
        val manager = AppWidgetManager.getInstance(context)
        val widget = ComponentName(context, kind.provider)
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
}
