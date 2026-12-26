/*
 * TitleSheets.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.ActivityNotFoundException
import android.content.Intent
import android.text.InputType
import android.widget.EditText
import android.widget.FrameLayout
import androidx.annotation.StringRes
import androidx.core.net.toUri
import androidx.core.view.isGone
import androidx.core.view.isVisible
import androidx.lifecycle.lifecycleScope
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import java.io.IOException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.ActionSheet
import org.moire.ultrasonic.adapters.SheetAction
import org.moire.ultrasonic.adapters.SheetContent
import org.moire.ultrasonic.adapters.TitleRow
import org.moire.ultrasonic.discs.OpenLibrary
import org.moire.ultrasonic.discs.PlayedOn
import org.moire.ultrasonic.discs.Thing
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleFactsForm
import org.moire.ultrasonic.discs.TitleForm
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleNote
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.discs.normed
import org.moire.ultrasonic.model.DiscListModel
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.UiUtil.toast
import timber.log.Timber

/** What can be done with the movies, shows and games of the Discs page. */
class TitleSheets(private val page: DiscsFragment, private val model: DiscListModel) {
    private val context get() = page.requireContext()
    private val belongings
        get() = BelongingSheets(context, model::belongings, model::changeBelongings)

    fun add(kind: TitleKind) = TitleForm.show(context, model.blank(kind), help(kind)) { new ->
        model.changeTitles { own(new) }
    }

    private fun help(kind: TitleKind) = TitleForm.Help(
        model.formatsOf(kind),
        scan = { onCode ->
            page.scan { code ->
                onCode(code)
                model.owned(kind, code)?.let {
                    page.toast(context.getString(R.string.kind_have, it.name))
                }
            }
        },
        lookUp = ::lookUp
    )

    private fun lookUp(query: String, onFound: (OpenLibrary.Book) -> Unit) {
        page.toast(R.string.kind_looking)
        page.viewLifecycleOwner.lifecycleScope.launch {
            val found = try {
                withContext(Dispatchers.IO) { model.books.find(query) }
            } catch (e: IOException) {
                Timber.i(e, "Open Library was not reached")
                null
            }
            when {
                found == null -> page.toast(R.string.kind_not_reached)
                found.isEmpty() -> page.toast(R.string.kind_not_found)
                else -> choose(found, onFound)
            }
        }
    }

    private fun choose(found: List<OpenLibrary.Book>, onFound: (OpenLibrary.Book) -> Unit) {
        val lines = found.map { SongText.line(it.title, it.by, it.year) }
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.kind_found)
            .setItems(lines.toTypedArray()) { _, at -> onFound(found[at]) }
            .setNegativeButton(R.string.common_cancel, null)
            .setNeutralButton(R.string.kind_open_library) { _, _ ->
                open(OpenLibrary.SITE, R.string.kind_no_browser)
            }
            .show()
    }

    fun show(row: TitleRow) = ActionSheet.show(
        context,
        SheetContent(
            title = row.name,
            subtitle = row.line(context.resources),
            loadCover = { it.isGone = true },
            primary = actionsOf(row),
            more = emptyList(),
            loadDetails = {
                it.isSingleLine = false
                it.text = listOf(
                    TitleText.details(context.resources, row.facts),
                    (row as? TitleRow.Owned)?.let { own -> belongings.details(Thing.of(own.title)) }
                ).filterNot(String?::isNullOrEmpty).joinToString("\n")
                it.isVisible = it.text.isNotEmpty()
            }
        )
    )

    private fun actionsOf(row: TitleRow) = buildList {
        val kind = row.named.kind
        val rate = if (kind.hasStatus) R.string.title_rate else R.string.shelf_rating
        add(SheetAction(context.getString(rate)) { rate(row) })
        if (kind == TitleKind.BOOK) {
            add(SheetAction(context.getString(R.string.kind_place)) { place(row) })
        }
        if (kind == TitleKind.GAME) {
            add(SheetAction(context.getString(R.string.title_play_time)) { playTime(row) })
        }
        when (row) {
            is TitleRow.Steam ->
                add(SheetAction(context.getString(R.string.title_open_store)) { openStore(row) })

            is TitleRow.Owned -> {
                add(SheetAction(context.getString(R.string.disc_edit)) { edit(row.title) })
                addAll(belongings.actions(Thing.of(row.title)))
                if (kind == TitleKind.ITEM) {
                    add(
                        SheetAction(context.getString(R.string.kind_rename)) {
                            rename(row.title.formatName)
                        }
                    )
                }
                add(
                    SheetAction(context.getString(R.string.disc_remove_owned)) {
                        model.changeTitles { disown(row.title) }
                    }
                )
            }
        }
    }

    private fun place(row: TitleRow) {
        val before = row.facts.place?.takeIf { it.what == TitleNote.What.PROGRESS }
        val pages = (row as? TitleRow.Owned)?.title?.pages
        TitleFactsForm.place(context, row.named, before, pages) { note, isSaid ->
            model.changeTitles { if (isSaid) reach(note) else say(note, false) }
        }
    }

    private fun rename(collection: String) {
        val field = EditText(context).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_SENTENCES
            setText(collection)
        }
        val side = context.resources.getDimensionPixelSize(R.dimen.liner_pad)
        val frame = FrameLayout(context).apply {
            setPadding(side, 0, side, 0)
            addView(field)
        }
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.kind_rename)
            .setView(frame)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.common_save) { _, _ ->
                val name = field.text.toString().trim()
                if (name.isNotEmpty() && name != collection) {
                    model.rename(collection, name)
                }
            }
            .show()
    }

    private fun rate(row: TitleRow) =
        TitleFactsForm.rate(context, row.named, row.facts) { changes ->
            if (changes.isNotEmpty()) model.changeTitles { say(changes) }
        }

    private fun playTime(row: TitleRow) {
        val typed = row.facts.times.filter { normed(it.source) != normed(PlayedOn.STEAM) }
        // A Steam game was played on a PC, but that time is known already.
        val machine = (row as? TitleRow.Owned)?.title?.formatName.orEmpty()
        TitleFactsForm.playTime(context, row.named, typed, machine) { note, isSaid ->
            model.changeTitles { say(note, isSaid) }
        }
    }

    private fun edit(title: Title) = TitleForm.show(context, title, help(title.kind)) { new ->
        model.correct(title, new)
    }

    private fun openStore(row: TitleRow.Steam) {
        open("https://store.steampowered.com/app/${row.game.appId}/", R.string.title_no_store)
    }

    private fun open(address: String, @StringRes failed: Int) {
        try {
            page.startActivity(Intent(Intent.ACTION_VIEW, address.toUri()))
        } catch (e: ActivityNotFoundException) {
            Timber.i(e, "No app for a web page")
            page.toast(failed)
        }
    }
}
