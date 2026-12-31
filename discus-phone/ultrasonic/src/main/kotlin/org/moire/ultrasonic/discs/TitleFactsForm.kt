/*
 * TitleFactsForm.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.annotation.SuppressLint
import android.app.DatePickerDialog
import android.content.Context
import android.view.LayoutInflater
import android.view.View
import android.view.WindowManager
import android.widget.Button
import android.widget.CheckBox
import android.widget.EditText
import android.widget.RatingBar
import androidx.core.view.isVisible
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.textfield.MaterialAutoCompleteTextView
import java.time.LocalDate
import org.moire.ultrasonic.R

/** Asks what the user thinks of a title, how far they are, and how long they played. */
object TitleFactsForm {
    private const val HOUR = 60L
    private const val HALVES = 2
    private const val WHOLE = 100

    /** Gives back each fact that changed; false with one that is to go. */
    @SuppressLint("InflateParams") // a dialog has no parent yet
    fun rate(
        context: Context,
        title: Named,
        facts: TitleFacts,
        onDone: (List<Pair<TitleNote, Boolean>>) -> Unit
    ) {
        val view = LayoutInflater.from(context).inflate(R.layout.title_facts, null)
        val stars = view.findViewById<RatingBar>(R.id.title_rating)
        val clear = view.findViewById<View>(R.id.title_clear_rating)

        // Not gone, so that nothing moves away under the finger.
        fun showClear() {
            clear.visibility = if (stars.rating > 0) View.VISIBLE else View.INVISIBLE
        }
        stars.rating = (facts.rating ?: 0).toFloat() / HALVES
        stars.setOnRatingBarChangeListener { _, _, _ -> showClear() }
        clear.setOnClickListener { stars.rating = 0f }
        showClear()
        val progress = Progress(view, title.kind, facts)

        MaterialAlertDialogBuilder(context)
            .setTitle(title.name)
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.common_save) { _, _ ->
                val rating = (stars.rating * HALVES).toInt().takeIf { it > 0 }
                val rated = TitleNote(title, TitleNote.What.RATING, rating?.toString())
                val status =
                    TitleNote(title, TitleNote.What.STATUS, progress.status, progress.date)
                onDone(
                    listOfNotNull(
                        (rated to (rating != null)).takeIf { rating != facts.rating },
                        (status to (status.value != null))
                            .takeIf { status.value != facts.status || status.date != facts.date }
                    )
                )
            }
            .show()
    }

    /** The statuses, of which none needs to be chosen, and the day of the one that is. */
    private class Progress(private val view: View, kind: TitleKind, facts: TitleFacts) {
        var status = facts.status
        var date = facts.date
        private val row = view.findViewById<View>(R.id.title_date_row)
        private val day = view.findViewById<Button>(R.id.title_date)
        private val clear = view.findViewById<View>(R.id.title_clear_date)

        init {
            val group = view.findViewById<ChipGroup>(R.id.title_status)
            group.isVisible = kind.hasStatus
            val inflater = LayoutInflater.from(view.context)
            TitleStatus.entries.forEach { choice ->
                val chip = inflater.inflate(R.layout.widget_chip, group, false) as Chip
                chip.id = View.generateViewId()
                chip.setText(choice.titleFor(kind))
                group.addView(chip)
                chip.isChecked = choice.word == status
                chip.setOnClickListener {
                    status = choice.word.takeIf { chip.isChecked }
                    // The day was that of the other status.
                    date = null
                    show()
                }
            }
            day.setOnClickListener { pick() }
            clear.setOnClickListener {
                date = null
                show()
            }
            show()
        }

        private fun show() {
            row.isVisible = status != null
            clear.isVisible = date != null
            day.text = TitleText.day(date)?.let(TitleText::day)
                ?: date ?: view.context.getString(R.string.title_add_date)
        }

        private fun pick() {
            val now = TitleText.day(date) ?: LocalDate.now()
            DatePickerDialog(
                view.context,
                { _, year, month, dayOfMonth ->
                    date = LocalDate.of(year, month + 1, dayOfMonth).toString()
                    show()
                },
                now.year,
                now.monthValue - 1,
                now.dayOfMonth
            ).show()
        }
    }

    /**
     * Asks how long [title] was played somewhere, by default on [machine]. [times] are the ones
     * that were typed or read before; Steam's own list can't be changed.
     */
    @SuppressLint("InflateParams") // a dialog has no parent yet
    fun playTime(
        context: Context,
        title: Named,
        times: List<PlayedOn>,
        machine: String,
        onDone: (TitleNote, Boolean) -> Unit
    ) {
        val view = LayoutInflater.from(context).inflate(R.layout.title_time, null)
        val source = view.findViewById<MaterialAutoCompleteTextView>(R.id.title_source)
        val hours = view.findViewById<EditText>(R.id.title_hours)
        val minutes = view.findViewById<EditText>(R.id.title_minutes)
        fun known() = times.find { normed(it.source) == normed(source.text.toString()) }
        fun fill() {
            val all = known()?.minutes ?: 0
            hours.setText((all / HOUR).takeIf { all > 0 }?.toString())
            minutes.setText((all % HOUR).takeIf { all > 0 }?.toString())
        }
        val names = times.map { it.source } + title.kind.formats.values
        source.setSimpleItems(names.distinctBy(::normed).toTypedArray())
        source.setText(machine.ifEmpty { times.firstOrNull()?.source.orEmpty() }, false)
        source.setOnItemClickListener { _, _, _, _ -> fill() }
        fill()

        val dialog = MaterialAlertDialogBuilder(context)
            .setTitle(R.string.title_play_time)
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.common_save) { _, _ ->
                val all = numberIn(hours) * HOUR + numberIn(minutes)
                val before = known()
                val name = before?.source ?: source.text.toString().trim()
                val time = PlayedOn(name, all, before?.includes.orEmpty())
                if (name.isNotEmpty() && all != (before?.minutes ?: 0)) {
                    onDone(TitleNote(title, TitleNote.What.TIME, time = time), all > 0)
                }
            }
            .create()
        @Suppress("DEPRECATION") // what replaces it needs Android 11
        dialog.window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        dialog.show()
    }

    /** Asks how far the book [title] is; one that was here before can be taken away. */
    @SuppressLint("InflateParams") // a dialog has no parent yet
    fun place(
        context: Context,
        title: Named,
        before: TitleNote?,
        pages: Int?,
        onDone: (TitleNote, Boolean) -> Unit
    ) {
        val view = LayoutInflater.from(context).inflate(R.layout.title_place, null)
        val at = view.findViewById<EditText>(R.id.title_page)
        val end = view.findViewById<EditText>(R.id.title_last_page)
        val percent = view.findViewById<CheckBox>(R.id.title_percent)
        at.setText(before?.value)
        end.setText((before?.of ?: pages)?.toString())
        val endBox = view.findViewById<View>(R.id.title_last_page_box)
        percent.setOnCheckedChangeListener { _, isOn -> endBox.isVisible = !isOn }
        percent.isChecked = before?.isPercent == true
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.kind_place)
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.common_save) { _, _ ->
                val isPercent = percent.isChecked
                val last = numberIn(end).toInt().takeIf { it > 0 && !isPercent }
                val most = if (isPercent) WHOLE else last ?: Int.MAX_VALUE
                val page = numberIn(at).toInt().coerceAtMost(most)
                val what = TitleNote.What.PROGRESS
                val note = TitleNote(title, what, "$page", of = last, isPercent = isPercent)
                if (page > 0 || before != null) onDone(note, page > 0)
            }
            .show()
    }

    private fun numberIn(field: EditText) = field.text.toString().toLongOrNull() ?: 0
}
