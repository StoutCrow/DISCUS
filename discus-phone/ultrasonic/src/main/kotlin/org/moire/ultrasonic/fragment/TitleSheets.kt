/*
 * TitleSheets.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.ActivityNotFoundException
import android.content.Intent
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.text.InputType
import android.view.Gravity
import android.view.LayoutInflater
import android.view.MotionEvent
import android.view.View
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import androidx.annotation.StringRes
import androidx.core.net.toUri
import androidx.core.view.isGone
import androidx.core.view.isVisible
import androidx.lifecycle.lifecycleScope
import coil3.load
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.progressindicator.LinearProgressIndicator
import java.io.IOException
import java.time.LocalDate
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
import org.moire.ultrasonic.discs.ProgressState
import org.moire.ultrasonic.discs.Thing
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleDetail
import org.moire.ultrasonic.discs.TitleFactsForm
import org.moire.ultrasonic.discs.TitleForm
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleNote
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.discs.normed
import org.moire.ultrasonic.model.DiscListModel
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.view.ShelfCase
import org.moire.ultrasonic.view.ShelfPicture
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
            subtitle = (row as? TitleRow.Owned)?.about(context.resources)
                ?: row.line(context.resources),
            loadCover = { cover ->
                val picture = (row as? TitleRow.Owned)?.poster
                cover.isGone = picture == null
                cover.load(picture)
            },
            primary = actionsOf(row),
            more = emptyList(),
            badges = badgesOf(row),
            loadExtra = extraOf(row),
            loadDetails = {
                it.isSingleLine = false
                val owned = (row as? TitleRow.Owned)?.title
                val known = owned?.let { TitleText.lines(context.resources, it.details) }.orEmpty()
                it.text = (
                    known + TitleText.details(context.resources, row.facts) +
                        owned?.let { own -> belongings.details(Thing.of(own)) }
                    ).filterNot(String?::isNullOrEmpty).joinToString("\n")
                it.isVisible = it.text.isNotEmpty()
            }
        )
    )

    private fun badgesOf(row: TitleRow): List<String> = buildList {
        val owned = row as? TitleRow.Owned
        owned?.lentTo?.let { add(context.getString(R.string.loan_to, it)) }
        owned?.title?.details?.get(TitleDetail.SEASON_EPISODE)?.let { add(it) }
        owned?.title?.details?.get(TitleDetail.SERIES)?.let { add(it) }
    }

    private fun extraOf(row: TitleRow): ((FrameLayout) -> Unit)? {
        val kind = row.named.kind
        val owned = (row as? TitleRow.Owned)?.title
        val people = if (kind == TitleKind.MOVIE && owned != null) peopleOf(owned) else emptyList()
        val hasProgress = kind.hasStatus
        val hasPlaytime = kind == TitleKind.GAME && row.facts.times.isNotEmpty()
        val hasBookProgress = kind == TitleKind.BOOK && row.facts.place != null
        val hasInspect = row is TitleRow.Owned
        if (!hasInspect && !hasProgress && people.isEmpty() && !hasPlaytime && !hasBookProgress) {
            return null
        }
        return { container ->
            val pad = context.resources.getDimensionPixelSize(R.dimen.liner_pad)
            val panel = LinearLayout(context).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(pad, 0, pad, pad / 2)
            }
            if (row is TitleRow.Owned) {
                panel.addView(buildTitleInspectCard(row))
            }
            if (hasProgress) panel.addView(progressChips(row))
            if (hasBookProgress) bookProgressView(row, owned)?.let(panel::addView)
            if (hasPlaytime) panel.addView(playtimeBreakdown(row))
            if (people.isNotEmpty()) panel.addView(peopleChips(people))
            container.addView(panel)
        }
    }

    private fun buildTitleInspectCard(row: TitleRow.Owned): View {
        val density = context.resources.displayMetrics.density
        val title = row.title
        val card = LinearLayout(context).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            val pad = (12 * density).toInt()
            setPadding(pad, pad, pad, pad)
            background = GradientDrawable().apply {
                cornerRadius = 12f * density
                setColor(0x14888888)
                setStroke((1 * density).toInt().coerceAtLeast(1), 0x33888888)
            }
        }
        val picture = ShelfPicture(context, null).apply {
            show(
                ShelfCase.BOX,
                row.name,
                title.formatName,
                isOwned = true
            )
            row.poster?.let { load(it) }
        }
        attachTilt(picture, density)
        val picWidth = (82 * density).toInt()
        card.addView(
            picture,
            LinearLayout.LayoutParams(picWidth, LinearLayout.LayoutParams.WRAP_CONTENT)
        )

        val specs = buildList {
            add(title.name)
            val meta = listOfNotNull(
                title.formatName.takeIf { it.isNotBlank() },
                title.year?.toString(),
                mediaFormHint(title)
            ).joinToString(" · ")
            if (meta.isNotBlank()) add(meta)
            val detailLines = TitleText.lines(context.resources, title.details)
            addAll(detailLines.take(4))
            title.barcode?.takeIf { it.isNotBlank() }?.let { add("Barcode: $it") }
        }.joinToString("\n")

        card.addView(
            TextView(context).apply {
                setPadding((12 * density).toInt(), 0, 0, 0)
                text = specs
                textSize = 12.5f
                setTypeface(typeface, Typeface.NORMAL)
            },
            LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        )
        return LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            addView(
                card,
                LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.MATCH_PARENT,
                    LinearLayout.LayoutParams.WRAP_CONTENT
                ).apply { bottomMargin = (8 * density).toInt() }
            )
        }
    }

    private fun mediaFormHint(title: Title): String? = when (title.kind) {
        TitleKind.GAME -> {
            val fmt = title.formatName.lowercase()
            when {
                "switch" in fmt || "ds" in fmt || "game boy" in fmt || "n64" in fmt ||
                    "nes" in fmt || "snes" in fmt || "genesis" in fmt || "vita" in fmt -> "Cartridge"

                "steam" in fmt || "digital" in fmt -> "Digital"

                else -> "Case & Disc"
            }
        }

        TitleKind.MOVIE -> "Movie Case"

        TitleKind.BOARDGAME -> "Board Game"

        TitleKind.CONSOLE -> "Console & Specs"

        TitleKind.TECH, TitleKind.ITEM -> "Hardware & Specs"

        TitleKind.CARD -> "Card"

        TitleKind.BOOK -> if (title.isComic) "Comic / Graphic Novel" else "Book"
    }

    private fun attachTilt(target: View, density: Float) {
        target.cameraDistance = 5000f * density
        target.setOnTouchListener { v, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE -> {
                    val nx = ((event.x / v.width.coerceAtLeast(1)) - 0.5f) * 2f
                    val ny = ((event.y / v.height.coerceAtLeast(1)) - 0.5f) * 2f
                    v.rotationY = nx.coerceIn(-1f, 1f) * 14f
                    v.rotationX = -ny.coerceIn(-1f, 1f) * 14f
                }

                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    v.animate().rotationX(0f).rotationY(0f).setDuration(180L).start()
                    if (event.actionMasked == MotionEvent.ACTION_UP) v.performClick()
                }
            }
            true
        }
    }

    private fun progressChips(row: TitleRow): ChipGroup {
        val current = ProgressState.of(row.facts)
        val group = ChipGroup(context).apply {
            isSingleSelection = true
            isSelectionRequired = true
        }
        val inflater = LayoutInflater.from(context)
        ProgressState.entries.forEach { state ->
            val chip = (inflater.inflate(R.layout.shelf_menu_chip, group, false) as Chip).apply {
                id = View.generateViewId()
                text = context.getString(state.labelRes)
                isCheckable = true
                isCloseIconVisible = false
                isChecked = state == current
                setOnClickListener {
                    val date = if (state == ProgressState.FINISHED) {
                        row.facts.date ?: LocalDate.now().toString()
                    } else {
                        row.facts.date
                    }
                    val note = TitleNote(row.named, TitleNote.What.STATUS, state.status.word, date)
                    model.changeTitles { say(note, true) }
                }
            }
            group.addView(chip)
        }
        return group
    }

    private fun bookProgressView(row: TitleRow, owned: Title?): View? {
        val place = row.facts.place ?: return null
        val text = TitleText.place(context.resources, place) ?: return null
        val wrap = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(0, 8, 0, 4)
        }
        wrap.addView(
            TextView(context).apply {
                this.text = text
                setTextAppearance(
                    com.google.android.material.R.style.TextAppearance_Material3_BodySmall
                )
            }
        )
        val at = place.value?.toIntOrNull()
        val total = place.of ?: owned?.pages
        if (at != null && total != null && total > 0) {
            val pct = if (place.isPercent) {
                at.coerceIn(
                    0,
                    100
                )
            } else {
                (at * 100 / total).coerceIn(0, 100)
            }
            wrap.addView(
                LinearProgressIndicator(context).apply {
                    max = 100
                    progress = pct
                    setPadding(0, 4, 0, 0)
                }
            )
        }
        return wrap
    }

    private fun playtimeBreakdown(row: TitleRow): View {
        val total = TitleText.length(context.resources, row.facts.minutes) ?: "0 min"
        val parts = row.facts.times.joinToString(" \u00B7 ") { time ->
            val len = TitleText.length(context.resources, time.minutes) ?: "0 min"
            "${time.source}: $len"
        }
        return TextView(context).apply {
            text = context.getString(R.string.title_playtime_total, total) +
                if (row.facts.times.size > 1) "\n$parts" else ""
            setPadding(0, 8, 0, 4)
            setTextAppearance(
                com.google.android.material.R.style.TextAppearance_Material3_BodySmall
            )
        }
    }

    private fun peopleOf(title: Title): List<String> = listOfNotNull(
        title.details[TitleDetail.DIRECTOR],
        title.details[TitleDetail.CAST]
    ).flatMap { it.split(',', ';') }
        .map(String::trim)
        .filter(String::isNotEmpty)
        .distinct()

    private fun peopleChips(people: List<String>): ChipGroup {
        val group = ChipGroup(context).apply { setPadding(0, 8, 0, 0) }
        val inflater = LayoutInflater.from(context)
        people.forEach { person ->
            val chip = (inflater.inflate(R.layout.shelf_menu_chip, group, false) as Chip).apply {
                id = View.generateViewId()
                text = person
                isCloseIconVisible = false
                setOnClickListener { showPersonTitles(person) }
            }
            group.addView(chip)
        }
        return group
    }

    private fun showPersonTitles(person: String) {
        val needle = normed(person)
        val state = model.titleState
        val matches = state.titles.filter { title ->
            title.kind == TitleKind.MOVIE && peopleOf(title).any { normed(it) == needle }
        }
        if (matches.isEmpty()) return
        val names = matches.map { SongText.line(it.name, it.year) }.toTypedArray()
        MaterialAlertDialogBuilder(context)
            .setTitle(context.getString(R.string.kind_titles_with_person, person))
            .setItems(names) { _, at ->
                val picked = matches[at]
                show(
                    TitleRow.Owned(
                        picked,
                        state.book.factsOf(picked.named),
                        lentTo = model.belongings.loan(Thing.of(picked))?.who
                    )
                )
            }
            .setNegativeButton(R.string.common_cancel, null)
            .show()
    }

    private fun actionsOf(row: TitleRow) = buildList {
        val kind = row.named.kind
        if (row is TitleRow.Audio) {
            add(
                SheetAction(context.getString(R.string.kind_listen), R.drawable.ic_sheet_play) {
                    model.player.play(row.book)
                    AirBar.open(page, model.player)
                }
            )
        }
        val rate = if (kind.hasStatus) R.string.title_rate else R.string.shelf_rating
        if (kind.hasRating) add(SheetAction(context.getString(rate)) { rate(row) })
        if (kind == TitleKind.BOOK) {
            add(SheetAction(context.getString(R.string.kind_place)) { place(row) })
        }
        if (kind == TitleKind.GAME) {
            add(SheetAction(context.getString(R.string.title_play_time)) { playTime(row) })
        }
        when (row) {
            is TitleRow.Steam ->
                add(SheetAction(context.getString(R.string.title_open_store)) { openStore(row) })

            is TitleRow.Audio -> Unit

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
