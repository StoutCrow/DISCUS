/*
 * EventForm.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.annotation.SuppressLint
import android.app.DatePickerDialog
import android.content.Context
import android.content.DialogInterface
import android.text.InputType
import android.view.LayoutInflater
import android.view.WindowManager
import android.widget.EditText
import android.widget.RatingBar
import androidx.annotation.IdRes
import androidx.core.widget.doAfterTextChanged
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.textfield.MaterialAutoCompleteTextView
import com.google.android.material.textfield.TextInputLayout
import java.time.LocalDate
import org.moire.ultrasonic.R
import org.moire.ultrasonic.diary.DiaryEvent
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.model.DiaryModel

/** The dialog in which a concert or event is typed or corrected. */
object EventForm {
    private const val HALVES = 2

    @Suppress("CyclomaticComplexMethod", "LongMethod") // one line for each field
    @SuppressLint("InflateParams") // a dialog has no parent yet
    fun show(context: Context, before: DiaryEvent, onDone: (DiaryEvent) -> Unit) {
        val view = LayoutInflater.from(context).inflate(R.layout.event_form, null)
        fun field(@IdRes id: Int, text: String?) =
            view.findViewById<EditText>(id).apply { setText(text) }

        val kinds = DiaryModel.KINDS.mapValues { context.getString(it.value) }
        val kind = view.findViewById<MaterialAutoCompleteTextView>(R.id.event_kind)
        kind.setSimpleItems(kinds.values.toTypedArray())
        kind.inputType = InputType.TYPE_NULL
        kind.setText(kinds[before.kind] ?: before.kind, false)
        val artist = field(R.id.event_artist, before.artist)
        val title = field(R.id.event_title, before.title)
        val date = field(R.id.event_date, before.date)
        val end = field(R.id.event_end, before.endDate)
        val venue = field(R.id.event_venue, before.venue)
        val city = field(R.id.event_city, before.city)
        val seat = field(R.id.event_seat, before.seat)
        val price = field(R.id.event_price, before.price)
        val with = field(R.id.event_with, before.with)
        val notes = field(R.id.event_notes, before.notes)
        val stars = view.findViewById<RatingBar>(R.id.event_rating)
        stars.rating = (before.rating ?: 0).toFloat() / HALVES
        pickDay(view.findViewById(R.id.event_date_box), date)
        pickDay(view.findViewById(R.id.event_end_box), end)

        fun EditText.typed() = text.toString().trim().ifEmpty { null }
        fun filledIn() = before.copy(
            kind = kinds.entries.find { it.value == kind.text.toString() }?.key ?: before.kind,
            title = title.typed(),
            artist = artist.typed(),
            date = date.typed(),
            endDate = end.typed(),
            venue = venue.typed(),
            city = city.typed(),
            seat = seat.typed(),
            price = price.typed(),
            with = with.typed(),
            rating = (stars.rating * HALVES).toInt().takeIf { it > 0 },
            notes = notes.typed()
        )

        val isNew = before.id.isEmpty()
        val dialog = MaterialAlertDialogBuilder(context)
            .setTitle(if (isNew) R.string.diary_add else R.string.diary_edit)
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.common_save) { _, _ -> onDone(filledIn()) }
            .create()
        @Suppress("DEPRECATION") // what replaces it needs Android 11
        dialog.window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        dialog.show()
        val done = dialog.getButton(DialogInterface.BUTTON_POSITIVE)
        fun isDate(field: EditText) = field.typed()?.let { DiaryEvent.shown(it) != null } != false
        fun check() {
            val hasName = title.typed() != null || artist.typed() != null
            done.isEnabled = hasName && isDate(date) && isDate(end)
        }
        listOf(title, artist, date, end).forEach { it.doAfterTextChanged { check() } }
        check()
    }

    /** A whole day can be picked; only a month or year is typed. */
    private fun pickDay(box: TextInputLayout, field: EditText) = box.setEndIconOnClickListener {
        val now = TitleText.day(field.text.toString()) ?: LocalDate.now()
        DatePickerDialog(
            box.context,
            { _, year, month, day ->
                field.setText(LocalDate.of(year, month + 1, day).toString())
            },
            now.year,
            now.monthValue - 1,
            now.dayOfMonth
        ).show()
    }
}
