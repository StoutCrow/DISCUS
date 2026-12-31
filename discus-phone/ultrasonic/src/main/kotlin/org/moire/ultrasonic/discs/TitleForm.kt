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
import android.view.View
import android.view.ViewGroup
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

/** The dialog in which something on a shelf that isn't music is typed or corrected. */
object TitleForm {
    private const val LINES = 4

    /** What the page does for it. [formats] are the ones to choose from, as they are shown. */
    class Help(
        val formats: List<String>,
        val scan: ((String) -> Unit) -> Unit,
        val lookUp: (String, (OpenLibrary.Book) -> Unit) -> Unit
    )

    /** Shows [before], to be corrected if it has a name and else to be filled in. */
    @SuppressLint("InflateParams") // a dialog has no parent yet
    fun show(context: Context, before: Title, help: Help, onDone: (Title) -> Unit) {
        val view = LayoutInflater.from(context).inflate(R.layout.title_form, null)
        val fields = Fields(view, before, help)
        val words = KindText.of(before.kind)
        val dialog = MaterialAlertDialogBuilder(context)
            .setTitle(if (before.name.isEmpty()) words.add else words.edit)
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.common_save) { _, _ -> onDone(fields.filledIn()) }
            .create()
        @Suppress("DEPRECATION") // what replaces it needs Android 11
        dialog.window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        dialog.show()
        val done = dialog.getButton(DialogInterface.BUTTON_POSITIVE)
        fun check() {
            done.isEnabled = fields.isWhole
        }
        fields.name.doAfterTextChanged { check() }
        fields.formats.doAfterTextChanged { check() }
        check()
    }

    private class Fields(private val view: View, private val before: Title, help: Help) {
        private val kind = before.kind
        val name = field(R.id.title_name, before.name)
        private val year = field(R.id.title_year, before.year?.toString())
        private val barcode = field(R.id.title_barcode, before.barcode)
        private val by = field(R.id.title_by, before.by)
        private val pages = field(R.id.title_pages, before.pages?.toString())
        private val count = field(R.id.title_count, before.count.toString())
        private val details =
            TitleDetail.entries.filter { it.isOf(kind) }.associateWith(::addDetail)
        val formats: MaterialAutoCompleteTextView = view.findViewById(R.id.title_format)
        private val mark: CheckBox = view.findViewById(R.id.title_is_tv)
        private var cover = before.cover

        val isWhole get() = name.text.isNotBlank() && formats.text.isNotBlank()

        init {
            box(R.id.title_format_box).hint = view.context.getString(KindText.of(kind).format)
            formats.setSimpleItems(help.formats.toTypedArray())
            if (!kind.isOpen) formats.inputType = InputType.TYPE_NULL
            formats.setText(before.formatName, false)
            mark.isVisible = kind == TitleKind.MOVIE || kind == TitleKind.BOOK
            mark.isChecked = before.isTv || before.isComic
            if (kind == TitleKind.BOOK) mark.setText(R.string.kind_is_comic)
            box(R.id.title_by_box).isVisible = kind.hasMaker
            if (kind == TitleKind.BOOK) {
                box(R.id.title_by_box).hint = view.context.getString(R.string.kind_author)
            }
            box(R.id.title_pages_box).isVisible = kind == TitleKind.BOOK
            box(R.id.title_count_box).isVisible = kind != TitleKind.MOVIE && kind != TitleKind.GAME
            if (kind.isDevice) {
                box(R.id.title_name_box).hint = view.context.getString(R.string.kind_device_name)
            }
            box(R.id.title_barcode_box).setEndIconOnClickListener {
                help.scan { code ->
                    barcode.setText(code)
                    if (kind == TitleKind.BOOK && Isbn.isBook(code)) help.lookUp(code, ::fill)
                }
            }
            view.findViewById<View>(R.id.title_look_up).apply {
                isVisible = kind == TitleKind.BOOK
                setOnClickListener {
                    val isbn = code()?.takeIf(Isbn::isBook)
                    val query = isbn ?: name.text.toString().trim()
                    if (query.isNotEmpty()) help.lookUp(query, ::fill)
                }
            }
        }

        private fun field(@IdRes id: Int, text: String?) =
            view.findViewById<EditText>(id).apply { setText(text) }

        private fun addDetail(detail: TitleDetail): EditText {
            val list = view.findViewById<ViewGroup>(R.id.title_details)
            val box = LayoutInflater.from(view.context)
                .inflate(R.layout.title_detail, list, false) as TextInputLayout
            box.hint = view.context.getString(detail.label)
            list.addView(box)
            return requireNotNull(box.editText).apply {
                if (detail.isLong) {
                    inputType = inputType or InputType.TYPE_TEXT_FLAG_MULTI_LINE
                    maxLines = LINES
                }
                setText(before.details[detail])
            }
        }

        private fun box(@IdRes id: Int) = view.findViewById<TextInputLayout>(id)

        private fun fill(book: OpenLibrary.Book) {
            name.setText(book.title)
            by.setText(book.by)
            year.setText(book.year?.toString())
            pages.setText(book.pages?.toString())
            cover = book.cover
        }

        private fun code(): String? = barcode.text.toString().let { typed ->
            if (kind == TitleKind.BOOK) {
                Isbn.cleaned(typed)
            } else {
                typed.filter { it in '0'..'9' }.ifEmpty { null }
            }
        }

        private fun number(field: EditText) = field.text.toString().toIntOrNull()?.takeIf { it > 0 }

        private fun words(field: EditText) = field.text.toString().trim().ifEmpty { null }

        fun filledIn(): Title {
            val shown = formats.text.toString().trim()
            val format = before.format.takeIf { shown == before.formatName }
                ?: kind.shelfFormats.entries.find { it.value == shown }?.key ?: shown
            return before.copy(
                kind = if (format == before.format) kind else kind.withFormat(format),
                format = format,
                name = name.text.toString().trim(),
                year = number(year),
                barcode = code(),
                isTv = kind == TitleKind.MOVIE && mark.isChecked,
                isComic = kind == TitleKind.BOOK && mark.isChecked,
                by = words(by),
                pages = number(pages),
                cover = cover,
                count = number(count) ?: 1,
                details = before.details - details.keys + details.mapNotNull { (detail, field) ->
                    words(field)?.let { detail to it }
                }
            )
        }
    }
}
