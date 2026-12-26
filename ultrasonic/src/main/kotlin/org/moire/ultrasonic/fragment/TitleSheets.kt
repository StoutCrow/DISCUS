/*
 * TitleSheets.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.ActivityNotFoundException
import android.content.Intent
import androidx.core.net.toUri
import androidx.core.view.isGone
import androidx.core.view.isVisible
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.ActionSheet
import org.moire.ultrasonic.adapters.SheetAction
import org.moire.ultrasonic.adapters.SheetContent
import org.moire.ultrasonic.adapters.TitleRow
import org.moire.ultrasonic.discs.PlayedOn
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleFactsForm
import org.moire.ultrasonic.discs.TitleForm
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.discs.normed
import org.moire.ultrasonic.model.DiscListModel
import org.moire.ultrasonic.util.UiUtil.toast
import timber.log.Timber

/** What can be done with the movies, shows and games of the Discs page. */
class TitleSheets(private val page: DiscsFragment, private val model: DiscListModel) {
    private val context get() = page.requireContext()

    fun add(kind: TitleKind) = TitleForm.show(context, model.blank(kind)) { new ->
        model.changeTitles { own(new) }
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
                it.text = TitleText.details(context.resources, row.facts)
                it.isVisible = it.text.isNotEmpty()
            }
        )
    )

    private fun actionsOf(row: TitleRow) = buildList {
        add(SheetAction(context.getString(R.string.title_rate)) { rate(row) })
        if (row.named.kind == TitleKind.GAME) {
            add(SheetAction(context.getString(R.string.title_play_time)) { playTime(row) })
        }
        when (row) {
            is TitleRow.Steam ->
                add(SheetAction(context.getString(R.string.title_open_store)) { openStore(row) })

            is TitleRow.Owned -> {
                add(SheetAction(context.getString(R.string.disc_edit)) { edit(row.title) })
                add(
                    SheetAction(context.getString(R.string.disc_remove_owned)) {
                        model.changeTitles { disown(row.title) }
                    }
                )
            }
        }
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

    private fun edit(title: Title) = TitleForm.show(context, title) { new ->
        model.changeTitles { correct(title, new) }
    }

    private fun openStore(row: TitleRow.Steam) {
        val address = "https://store.steampowered.com/app/${row.game.appId}/"
        try {
            page.startActivity(Intent(Intent.ACTION_VIEW, address.toUri()))
        } catch (e: ActivityNotFoundException) {
            Timber.i(e, "No app for the store page")
            page.toast(R.string.title_no_store)
        }
    }
}
