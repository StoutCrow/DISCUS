/*
 * IconColourRow.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.view.View
import android.view.ViewGroup
import android.widget.ArrayAdapter
import android.widget.TextView
import androidx.appcompat.content.res.AppCompatResources
import androidx.preference.Preference
import androidx.preference.PreferenceFragmentCompat
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.snackbar.Snackbar
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.IconColour

/** The settings row that changes the colour of the app's icon. */
class IconColourRow(private val page: PreferenceFragmentCompat) {
    fun setUp() {
        val row = page.findPreference<Preference>("icon_colour") ?: return
        row.setSummary(IconColour.chosen.label)
        row.setOnPreferenceClickListener {
            choose(row)
            true
        }
    }

    private fun choose(row: Preference) {
        val context = page.requireContext()
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.settings_icon_colour)
            .setSingleChoiceItems(Icons(), IconColour.chosen.ordinal) { dialog, which ->
                val colour = IconColour.entries[which]
                if (colour != IconColour.chosen) {
                    Snackbar.make(
                        page.requireView(),
                        R.string.settings_icon_colour_when,
                        Snackbar.LENGTH_LONG
                    ).show()
                }
                IconColour.chosen = colour
                row.setSummary(IconColour.chosen.label)
                dialog.dismiss()
            }
            .setNegativeButton(R.string.common_cancel, null)
            .show()
    }

    private inner class Icons :
        ArrayAdapter<IconColour>(
            page.requireContext(),
            R.layout.icon_colour_item,
            IconColour.entries
        ) {
        override fun getView(position: Int, convertView: View?, parent: ViewGroup): View {
            val colour = IconColour.entries[position]
            val row = super.getView(position, convertView, parent) as TextView
            row.setText(colour.label)
            val icon = AppCompatResources.getDrawable(context, colour.icon)
            val size = (ICON_DP * context.resources.displayMetrics.density).toInt()
            icon?.setBounds(0, 0, size, size)
            row.setCompoundDrawablesRelative(icon, null, row.compoundDrawablesRelative[2], null)
            return row
        }
    }

    private companion object {
        const val ICON_DP = 40
    }
}
