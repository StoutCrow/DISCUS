/*
 * BelongingSheets.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.annotation.SuppressLint
import android.app.DatePickerDialog
import android.content.Context
import android.content.DialogInterface
import android.view.LayoutInflater
import android.view.WindowManager
import android.widget.Button
import android.widget.EditText
import androidx.annotation.StringRes
import androidx.core.view.isVisible
import androidx.core.widget.doAfterTextChanged
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.textfield.TextInputLayout
import java.math.BigDecimal
import java.time.LocalDate
import java.util.Currency
import java.util.Locale
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.SheetAction
import org.moire.ultrasonic.discs.Belonging
import org.moire.ultrasonic.discs.Belongings
import org.moire.ultrasonic.discs.InsuranceList
import org.moire.ultrasonic.discs.Thing
import org.moire.ultrasonic.discs.TitleText

/** Lending something of a shelf, and what was paid for it. [change] saves what was said. */
class BelongingSheets(
    private val context: Context,
    private val state: () -> Belongings.State,
    private val change: (Belongings.() -> Unit) -> Unit
) {
    fun actions(thing: Thing): List<SheetAction> {
        val loan = state().loan(thing)
        val paid = state().paid(thing)
        val lending = if (loan == null) {
            SheetAction(context.getString(R.string.loan_lend)) { lend(thing) }
        } else {
            SheetAction(context.getString(R.string.loan_back)) { change { takeAway(loan) } }
        }
        val price = SheetAction(context.getString(R.string.loan_price)) { price(thing, paid) }
        return listOf(lending, price)
    }

    /** What is known of it, for the top of its sheet. */
    fun details(thing: Thing): String = listOfNotNull(
        state().loan(thing)?.let(::said),
        state().paid(thing)?.let {
            listOfNotNull(
                context.getString(
                    R.string.loan_paid_for,
                    InsuranceList.money(it.amount, it.currency)
                ),
                it.day()?.let(TitleText::day)
            ).joinToString(", ")
        }
    ).joinToString("\n")

    fun said(loan: Belonging): String = listOfNotNull(
        context.getString(R.string.loan_to, loan.who),
        loan.day()?.let { context.getString(R.string.loan_since, TitleText.day(it)) },
        TitleText.day(loan.due)?.let { context.getString(R.string.loan_due_on, TitleText.day(it)) }
    ).joinToString(", ")

    private fun lend(thing: Thing) {
        val form = Form(R.string.loan_lend, thing)
        form.second.isVisible = false
        val who = form.field(R.id.loan_first, R.string.loan_who, null, InputKind.NAME)
        val date = form.day(R.id.loan_date, R.string.loan_date, LocalDate.now().toString())
        val due = form.day(R.id.loan_due, R.string.loan_due, null)
        form.show({ who.text.isNotBlank() }, null) {
            val loan = Belonging(
                thing,
                Belonging.What.LOAN,
                who = who.text.toString().trim(),
                date = date.value,
                due = due.value
            )
            change { note(listOf(loan)) }
        }
    }

    private fun price(thing: Thing, before: Belonging?) {
        val form = Form(R.string.loan_price, thing)
        val last = state().all.values.filter { it.currency != null }.maxByOrNull { it.changedAt }
        val amount = form.field(
            R.id.loan_first,
            R.string.loan_amount,
            before?.amount?.toPlainString(),
            InputKind.AMOUNT
        )
        val currency = form.field(
            R.id.loan_second,
            R.string.loan_currency,
            before?.currency ?: last?.currency ?: localCurrency(),
            InputKind.CODE
        )
        val date = form.day(R.id.loan_date, R.string.loan_bought_on, before?.date)
        form.day(R.id.loan_due, R.string.loan_due, null).hide()
        fun typed() = amount.text.toString().replace(',', '.').toBigDecimalOrNull()
            ?.takeIf { it >= BigDecimal.ZERO }
        fun code() = currency.text.toString().trim().uppercase()
        val takeAway = before?.let { { change { takeAway(it) } } }
        form.show({ typed() != null && CODE.matches(code()) }, takeAway) {
            val price = Belonging(
                thing,
                Belonging.What.PAID,
                date = date.value,
                amount = typed(),
                currency = code()
            )
            change { note(listOf(price)) }
        }
    }

    private fun localCurrency() = try {
        Currency.getInstance(Locale.getDefault()).currencyCode
    } catch (@Suppress("SwallowedException") e: IllegalArgumentException) {
        // A language without a country has none.
        "USD"
    }

    private enum class InputKind(val type: Int) {
        NAME(android.text.InputType.TYPE_CLASS_TEXT or InputTypeFlags.WORDS),
        AMOUNT(android.text.InputType.TYPE_CLASS_NUMBER or InputTypeFlags.DECIMAL),
        CODE(android.text.InputType.TYPE_CLASS_TEXT or InputTypeFlags.CAPITALS)
    }

    private object InputTypeFlags {
        const val WORDS = android.text.InputType.TYPE_TEXT_FLAG_CAP_WORDS
        const val DECIMAL = android.text.InputType.TYPE_NUMBER_FLAG_DECIMAL
        const val CAPITALS = android.text.InputType.TYPE_TEXT_FLAG_CAP_CHARACTERS
    }

    /** A day that can be picked and taken away again. */
    private class Day(private val button: Button, @param:StringRes val name: Int, day: String?) {
        var value = day
            private set

        init {
            button.setOnClickListener { pick() }
            show()
        }

        fun hide() {
            button.isVisible = false
        }

        private fun show() {
            val day = TitleText.day(value)?.let(TitleText::day)
                ?: button.context.getString(R.string.title_add_date)
            button.text = button.context.getString(R.string.loan_day, name.words(), day)
        }

        private fun Int.words() = button.context.getString(this)

        private fun pick() {
            val now = TitleText.day(value) ?: LocalDate.now()
            val dialog = DatePickerDialog(
                button.context,
                { _, year, month, day -> set(LocalDate.of(year, month + 1, day).toString()) },
                now.year,
                now.monthValue - 1,
                now.dayOfMonth
            )
            dialog.setButton(
                DialogInterface.BUTTON_NEUTRAL,
                R.string.title_clear_date.words()
            ) { _, _ -> set(null) }
            dialog.show()
        }

        private fun set(day: String?) {
            value = day
            show()
        }
    }

    @SuppressLint("InflateParams") // a dialog has no parent yet
    private inner class Form(@param:StringRes val title: Int, private val thing: Thing) {
        private val view = LayoutInflater.from(context).inflate(R.layout.belonging_form, null)
        val second: TextInputLayout = view.findViewById(R.id.loan_second)

        fun field(id: Int, @StringRes hint: Int, text: String?, kind: InputKind): EditText {
            val box = view.findViewById<TextInputLayout>(id)
            box.hint = context.getString(hint)
            return checkNotNull(box.editText).apply {
                inputType = kind.type
                setText(text)
            }
        }

        fun day(id: Int, @StringRes name: Int, day: String?) = Day(view.findViewById(id), name, day)

        fun show(isWhole: () -> Boolean, takeAway: (() -> Unit)?, onDone: () -> Unit) {
            val builder = MaterialAlertDialogBuilder(context)
                .setTitle(title)
                .setMessage(thing.title)
                .setView(view)
                .setNegativeButton(R.string.common_cancel, null)
                .setPositiveButton(R.string.common_save) { _, _ -> onDone() }
            takeAway?.let { builder.setNeutralButton(R.string.loan_remove) { _, _ -> it() } }
            val dialog = builder.create()
            @Suppress("DEPRECATION") // what replaces it needs Android 11
            dialog.window
                ?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
            dialog.show()
            val done = dialog.getButton(DialogInterface.BUTTON_POSITIVE)
            done.isEnabled = isWhole()
            listOf(R.id.loan_first, R.id.loan_second).forEach {
                view.findViewById<TextInputLayout>(it).editText
                    ?.doAfterTextChanged { done.isEnabled = isWhole() }
            }
        }
    }

    private companion object {
        val CODE = Regex("[A-Z]{3}")
    }
}
