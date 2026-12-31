/*
 * TvRows.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.R

/** Rows of a settings page: a name, and what it is set to. */
class TvRows(private val screen: TvScreen, private val into: ViewGroup) {
    private val host = screen.host
    val count get() = into.childCount

    fun clear() = into.removeAllViews()

    fun focus(at: Int) {
        val rows = (0 until count).map(into::getChildAt)
        val target =
            rows.drop(at).firstOrNull { it.isFocusable } ?: rows.lastOrNull { it.isFocusable }
        target?.let(screen::focusOn)
    }

    fun heading(label: Int) {
        val title = host.layoutInflater.inflate(R.layout.tv_heading, into, false) as TextView
        title.setText(label)
        into.addView(title)
    }

    fun row(label: Int, value: () -> String, act: (refresh: () -> Unit) -> Unit) =
        row(host.getString(label), value, act)

    fun row(label: String, value: () -> String, act: (refresh: () -> Unit) -> Unit) {
        val row: View = host.layoutInflater.inflate(R.layout.tv_setting, into, false)
        row.findViewById<TextView>(R.id.tv_setting_name).text = label
        val shown = row.findViewById<TextView>(R.id.tv_setting_value)
        shown.text = value()
        row.setOnClickListener { act { shown.text = value() } }
        into.addView(row)
    }

    fun toggle(label: Int, on: () -> Boolean, set: (Boolean) -> Unit) =
        row(label, { screen.text(if (on()) R.string.tv_on else R.string.tv_off) }) { refresh ->
            set(!on())
            refresh()
        }

    /** One of [values], each with its name. */
    fun <T> choose(
        label: Int,
        values: List<T>,
        name: (T) -> String,
        now: () -> T,
        set: (T) -> Unit
    ) = row(label, { name(now()) }) { refresh ->
        pick(label, Array(values.size) { name(values[it]) }, values.indexOf(now())) {
            set(values[it])
            refresh()
        }
    }

    fun pick(label: Int, names: Array<String>, at: Int, picked: (Int) -> Unit) =
        pick(host.getString(label), names, at, picked)

    fun pick(label: String, names: Array<String>, at: Int, picked: (Int) -> Unit) {
        MaterialAlertDialogBuilder(host)
            .setTitle(label)
            .setSingleChoiceItems(names, at) { dialog, which ->
                picked(which)
                dialog.dismiss()
            }
            .show()
    }
}
