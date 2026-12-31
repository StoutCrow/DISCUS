/*
 * ShelfControls.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.content.res.ColorStateList
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.PopupMenu
import androidx.annotation.StringRes
import androidx.appcompat.widget.TooltipCompat
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import com.google.android.material.chip.Chip
import org.moire.ultrasonic.R
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.ProgressState
import org.moire.ultrasonic.discs.ShelfChoice
import org.moire.ultrasonic.discs.ShelfPart
import org.moire.ultrasonic.discs.ShelfShow
import org.moire.ultrasonic.discs.ShelfSort
import org.moire.ultrasonic.domain.Identifiable

/** The top of a shelf: all that can be picked for it. */
data class ShelfControls(
    val choice: ShelfChoice,
    /** Whether it has both movies and shows, or both discs and Steam games. */
    val hasParts: Boolean = false,
    /** Whether any item on this shelf is currently lent out. */
    val hasLoans: Boolean = false
) : Identifiable {
    override val id get() = "shelves"
    override val longId get() = longIdOf(id)
}

/** One thing to pick, with what it is now. */
private class ShelfMenu(
    @param:StringRes val title: Int,
    val options: List<Pair<Int, ShelfChoice>>,
    val now: Int
) {
    companion object {
        fun of(controls: ShelfControls): List<ShelfMenu> {
            val now = controls.choice
            val kind = now.kind
            val formats = listOf(null) + DiscFormat.entries
            val progresses = listOf(null) + ProgressState.entries
            return listOfNotNull(
                if (kind == null) {
                    menu(R.string.shelf_show, ShelfShow.entries, now.show, { it.title }) {
                        now.copy(show = it)
                    }
                } else {
                    menu(R.string.shelf_show, ShelfPart.entries, now.part, { it.titleFor(kind) }) {
                        now.copy(part = it)
                    }.takeIf { controls.hasParts }
                },
                menu(R.string.progress_label, progresses, now.progress, ::progressName) {
                    now.copy(progress = it)
                }.takeIf { kind?.hasStatus == true },
                menu(R.string.title_format, formats, now.format, ::formatName) {
                    now.copy(format = it)
                }.takeIf { kind == null },
                menu(R.string.shelf_look, now.looks, now.seen, { it.title }) {
                    now.copy(look = it)
                },
                menu(R.string.shelf_sort, ShelfSort.of(kind), now.order, { it.titleFor(kind) }) {
                    now.copy(sort = it)
                }
            )
        }

        private fun <T> menu(
            @StringRes title: Int,
            options: List<T>,
            now: T,
            name: (T) -> Int,
            pick: (T) -> ShelfChoice
        ) = ShelfMenu(title, options.map { name(it) to pick(it) }, options.indexOf(now))

        @StringRes
        private fun progressName(progress: ProgressState?) =
            progress?.labelRes ?: R.string.progress_all

        @StringRes
        private fun formatName(format: DiscFormat?) = when (format) {
            null -> R.string.shelf_all_formats
            DiscFormat.RECORD -> R.string.shelf_records
            DiscFormat.CD -> R.string.shelf_cds
            DiscFormat.TAPE -> R.string.shelf_tapes
        }
    }
}

class ShelfControlsBinder(private val onPick: (ShelfChoice) -> Unit) :
    ItemViewBinder<ShelfControls, ShelfControlsBinder.Holder>() {
    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val menus: ViewGroup = view.findViewById(R.id.shelf_menus)
        val lent: Chip = view.findViewById(R.id.shelf_lent)
        val marking: Chip = view.findViewById(R.id.shelf_marking)
        var shown: ShelfControls? = null
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup): Holder {
        val holder = Holder(inflater.inflate(R.layout.list_item_shelves, parent, false))
        holder.lent.setOnClickListener {
            holder.shown?.choice?.let { onPick(it.copy(lentOnly = !it.lentOnly)) }
        }
        holder.marking.setOnClickListener {
            holder.shown?.choice?.let { onPick(it.copy(isMarking = !it.isMarking)) }
        }
        return holder
    }

    override fun onBindViewHolder(holder: Holder, item: ShelfControls) {
        if (holder.shown == item) return
        holder.shown = item
        holder.lent.visibility =
            if (item.hasLoans || item.choice.lentOnly) View.VISIBLE else View.GONE
        holder.lent.isChecked = item.choice.lentOnly
        if (item.choice.lentOnly) {
            val density = holder.lent.resources.displayMetrics.density
            holder.lent.chipStrokeWidth = 1.5f * density
            holder.lent.chipStrokeColor = ColorStateList.valueOf(ACTIVE_STROKE)
        } else {
            holder.lent.chipStrokeWidth = 0f
        }
        holder.marking.visibility = if (item.choice.kind == null) View.VISIBLE else View.GONE
        holder.marking.isChecked = item.choice.isMarking
        TooltipCompat.setTooltipText(
            holder.marking,
            holder.marking.context.getString(R.string.shelf_marking_hint)
        )
        if (item.choice.isMarking) {
            val density = holder.marking.resources.displayMetrics.density
            holder.marking.chipStrokeWidth = 1.5f * density
            holder.marking.chipStrokeColor = ColorStateList.valueOf(ACTIVE_STROKE)
        } else {
            holder.marking.chipStrokeWidth = 0f
        }
        holder.menus.removeAllViews()
        ShelfMenu.of(item).forEach { addMenu(holder.menus, it) }
    }

    private fun addMenu(parent: ViewGroup, menu: ShelfMenu) {
        val chip = LayoutInflater.from(parent.context)
            .inflate(R.layout.shelf_menu_chip, parent, false) as Chip
        val title = chip.context.getString(menu.title)
        val now = chip.context.getString(menu.options[menu.now].first)
        chip.text = when (menu.title) {
            R.string.shelf_look, R.string.shelf_sort, R.string.title_format -> "$title: $now"
            else -> now
        }
        chip.contentDescription = "$title: $now"
        // A part of the chip here, not a way to take it off.
        chip.closeIconContentDescription = ""
        if ((
                menu.title == R.string.shelf_show ||
                    menu.title == R.string.title_format ||
                    menu.title == R.string.progress_label
                ) &&
            menu.now != 0
        ) {
            val density = chip.resources.displayMetrics.density
            chip.chipStrokeWidth = 1.5f * density
            chip.chipStrokeColor = ColorStateList.valueOf(ACTIVE_STROKE)
        }
        chip.setOnClickListener { open(chip, menu) }
        chip.setOnCloseIconClickListener { open(chip, menu) }
        parent.addView(chip)
    }

    private companion object {
        const val ACTIVE_STROKE = 0xFFD98A3C.toInt()
    }

    private fun open(chip: Chip, menu: ShelfMenu) = PopupMenu(chip.context, chip).run {
        menu.options.forEachIndexed { index, (title, choice) ->
            this.menu.add(1, index, index, title).setOnMenuItemClickListener {
                onPick(choice)
                true
            }
        }
        this.menu.setGroupCheckable(1, true, true)
        this.menu.getItem(menu.now).isChecked = true
        show()
    }
}
