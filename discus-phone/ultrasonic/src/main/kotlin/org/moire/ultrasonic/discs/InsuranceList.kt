/*
 * InsuranceList.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.discs

import android.content.res.Resources
import android.text.TextUtils
import java.math.BigDecimal
import java.text.NumberFormat
import java.time.LocalDate
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.SongText

/**
 * What is owned and what was paid for it, as one page that a browser can open and print. It names
 * no borrower and loads nothing.
 */
class InsuranceList(
    private val resources: Resources,
    discs: List<Disc>,
    titles: List<Title>,
    notes: Belongings.State
) {
    private data class Item(
        val shelf: String,
        val title: String,
        val by: String?,
        val format: String,
        val year: Int?,
        val barcode: String?,
        val count: Int,
        val paid: Belonging?
    )

    /** In the order of the shelves. */
    private val items = discs.sortedBy { it.format }.map {
        val format = text(it.format.title)
        val by = SongText.artists(it.artist)
        Item(format, it.album, by, format, it.year, it.barcode, 1, notes.paid(Thing.of(it)))
    } + titles.sortedBy { it.kind }.map {
        val isItem = it.kind == TitleKind.ITEM
        val shelf = if (isItem) it.format else text(KindText.of(it.kind).shelf)
        val format = if (isItem) "" else it.formatName
        val paid = notes.paid(Thing.of(it))
        Item(shelf, it.name, it.by, format, it.year, it.barcode, it.count, paid)
    }

    /** Null when no price is known. */
    val total get() = total(items)

    /** One for each currency: two are never added together. */
    private fun total(items: List<Item>): String? = items.mapNotNull { it.paid }
        .groupBy { it.currency.orEmpty() }.toSortedMap()
        .map { (currency, all) -> money(all.sumOf { it.amount ?: BigDecimal.ZERO }, currency) }
        .joinToString().ifEmpty { null }

    private fun text(id: Int) = resources.getString(id)

    fun html(made: LocalDate): String = buildString {
        fun safe(text: Any?) = TextUtils.htmlEncode("${text ?: ""}")
        val title = safe(text(R.string.loan_list))
        append("<!doctype html>\n<html><head><meta charset=\"utf-8\"><title>$title</title>\n")
        append("<style>$STYLE</style></head><body>\n<h1>$title</h1>\n<p>")
        val count = items.sumOf { it.count }
        append(safe(resources.getString(R.string.loan_list_made, TitleText.day(made))))
        append(" ${safe(resources.getQuantityString(R.plurals.n_items, count, count))}")
        val bare = items.filter { it.paid == null }.sumOf { it.count }
        if (bare > 0) append(", ${safe(resources.getString(R.string.loan_list_bare, bare))}")
        append(".</p>\n<p><strong>${safe(total ?: text(R.string.loan_no_prices))}</strong></p>\n")
        val columns = COLUMNS.joinToString("") { "<th>${safe(text(it))}</th>" }
        items.groupBy { normed(it.shelf) }.values.forEach { shelf ->
            append("<h2>${safe(shelf[0].shelf)}: ")
            append("${safe(total(shelf) ?: text(R.string.loan_no_prices))}</h2>\n")
            append("<table><thead><tr>$columns</tr></thead><tbody>\n")
            shelf.sortedWith(compareBy({ it.by?.lowercase() }, { it.title.lowercase() })).forEach {
                val paid = it.paid?.let { note -> money(note.amount, note.currency) }
                val cells = listOf(it.title, it.by, it.format, it.year, it.barcode, it.count) +
                    listOf(it.paid?.date, paid)
                append(
                    cells.joinToString("", "<tr>", "</tr>\n") { cell ->
                        "<td>${safe(cell)}</td>"
                    }
                )
            }
            append("</tbody></table>\n")
        }
        append("</body></html>\n")
    }

    companion object {
        private const val DECIMALS = 2
        private const val STYLE = "body{font:13px sans-serif;margin:24px;color:#111;" +
            "background:#fff}h1{font-size:22px}h2{font-size:15px;margin:24px 0 6px}" +
            "table{border-collapse:collapse;width:100%}th,td{border-bottom:1px solid #ccc;" +
            "padding:3px 8px 3px 0;text-align:left;vertical-align:top}" +
            "thead{display:table-header-group}tr{break-inside:avoid}"
        private val COLUMNS = listOf(
            R.string.title_name,
            R.string.loan_by,
            R.string.title_format,
            R.string.disc_year,
            R.string.disc_barcode,
            R.string.loan_count,
            R.string.loan_bought,
            R.string.loan_paid
        )

        fun money(amount: BigDecimal?, currency: String?): String {
            val digits = NumberFormat.getInstance().apply {
                minimumFractionDigits = DECIMALS
                maximumFractionDigits = DECIMALS
            }
            return "${digits.format(amount ?: BigDecimal.ZERO)} ${currency.orEmpty()}"
        }
    }
}
