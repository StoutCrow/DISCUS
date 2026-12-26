/*
 * TitleForm.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.annotation.SuppressLint
import android.content.Context
import android.content.DialogInterface
import android.text.InputType
import android.view.LayoutInflater
import android.view.WindowManager
import android.widget.CheckBox
import android.widget.EditText
import androidx.annotation.IdRes
import androidx.core.view.isVisible
import androidx.core.widget.doAfterTextChanged
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.textfield.MaterialAutoCompleteTextView
import com.google.android.material.textfield.TextInputLayout
import org.moire.ultrasonic.R

/** Asks for a movie or game that is owned on a disc. */
object TitleForm {
    /** Shows [before], to be corrected if it has a name and else to be filled in. */
    @SuppressLint("InflateParams") // a dialog has no parent yet
    fun show(context: Context, before: Title, onDone: (Title) -> Unit) {
        val kind = before.kind
        val isMovie = kind == TitleKind.MOVIE
        val view = LayoutInflater.from(context).inflate(R.layout.title_form, null)
        fun field(@IdRes id: Int, text: String?) =
            view.findViewById<EditText>(id).apply { setText(text) }

        val name = field(R.id.title_name, before.name)
        val year = field(R.id.title_year, before.year?.toString())
        val barcode = field(R.id.title_barcode, before.barcode)
        view.findViewById<TextInputLayout>(R.id.title_format_box).hint =
            context.getString(if (isMovie) R.string.title_format else R.string.title_machine)
        val formats = view.findViewById<MaterialAutoCompleteTextView>(R.id.title_format)
        formats.setSimpleItems(kind.formats.values.toTypedArray())
        // Any console can be typed; movies come in these formats only.
        if (isMovie) formats.inputType = InputType.TYPE_NULL
        formats.setText(before.formatName, false)
        val isTv = view.findViewById<CheckBox>(R.id.title_is_tv)
        isTv.isVisible = isMovie
        isTv.isChecked = before.isTv

        fun filledIn(): Title {
            val shown = formats.text.toString().trim()
            return before.copy(
                format = kind.formats.entries.find { it.value == shown }?.key
                    ?: before.format.takeIf { shown == before.formatName } ?: shown,
                name = name.text.toString().trim(),
                year = year.text.toString().toIntOrNull()?.takeIf { it > 0 },
                barcode = barcode.text.toString().filter { it in '0'..'9' }.ifEmpty { null },
                isTv = isTv.isChecked
            )
        }

        val dialog = MaterialAlertDialogBuilder(context)
            .setTitle(titleOf(isMovie, before.name.isNotEmpty()))
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.common_save) { _, _ -> onDone(filledIn()) }
            .create()
        @Suppress("DEPRECATION") // what replaces it needs Android 11
        dialog.window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        dialog.show()
        val done = dialog.getButton(DialogInterface.BUTTON_POSITIVE)
        fun check() {
            done.isEnabled = name.text.isNotBlank() && formats.text.isNotBlank()
        }
        name.doAfterTextChanged { check() }
        formats.doAfterTextChanged { check() }
        check()
    }

    private fun titleOf(isMovie: Boolean, isOld: Boolean) = when {
        isMovie && isOld -> R.string.title_edit_movie
        isMovie -> R.string.title_add_movie
        isOld -> R.string.title_edit_game
        else -> R.string.title_add_game
    }
}
