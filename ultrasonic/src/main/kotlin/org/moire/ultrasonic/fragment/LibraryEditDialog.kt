/*
 * LibraryEditDialog.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.annotation.SuppressLint
import android.content.Context
import android.view.LayoutInflater
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.CheckBox
import android.widget.TextView
import androidx.recyclerview.widget.ItemTouchHelper
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.LibraryLayout

/**
 * Edit for the Library home: drag rows into order and tick the ones to show. Saved to
 * [LibraryLayout]; [onSaved] redraws the home. Rows the server lacks stay hidden whatever
 * is ticked here.
 */
object LibraryEditDialog {
    fun show(context: Context, onSaved: () -> Unit) {
        val rows = LibraryTab.ordered(LibraryLayout.order).toMutableList()
        val hidden = LibraryTab.parse(LibraryLayout.hidden).toMutableSet()
        val list = RecyclerView(context).apply {
            layoutManager = LinearLayoutManager(context)
        }
        val adapter = EditAdapter(rows, hidden)
        val dragger = ItemTouchHelper(object : ItemTouchHelper.SimpleCallback(
            ItemTouchHelper.UP or ItemTouchHelper.DOWN,
            0
        ) {
            override fun onMove(
                recyclerView: RecyclerView,
                from: RecyclerView.ViewHolder,
                to: RecyclerView.ViewHolder
            ): Boolean {
                val a = from.bindingAdapterPosition
                val b = to.bindingAdapterPosition
                // The main lists and the rows under "More" stay in their own group.
                if (rows[a].main != rows[b].main) return false
                rows.add(b, rows.removeAt(a))
                adapter.notifyItemMoved(a, b)
                return true
            }

            override fun onSwiped(viewHolder: RecyclerView.ViewHolder, direction: Int) = Unit

            // Rows move by their handle only, so the list itself still scrolls.
            override fun isLongPressDragEnabled() = false
        })
        adapter.onHandleDown = dragger::startDrag
        list.adapter = adapter
        dragger.attachToRecyclerView(list)

        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.library_edit_title)
            .setView(list)
            .setPositiveButton(R.string.common_save) { _, _ ->
                LibraryLayout.order = LibraryTab.encode(rows)
                LibraryLayout.hidden = LibraryTab.encode(hidden)
                onSaved()
            }
            .setNegativeButton(R.string.common_cancel, null)
            .setNeutralButton(R.string.library_edit_reset) { _, _ ->
                LibraryLayout.order = ""
                LibraryLayout.hidden = ""
                onSaved()
            }
            .show()
    }

    private class EditAdapter(
        private val rows: List<LibraryTab>,
        private val hidden: MutableSet<LibraryTab>
    ) : RecyclerView.Adapter<EditAdapter.Holder>() {
        var onHandleDown: (RecyclerView.ViewHolder) -> Unit = {}

        class Holder(view: View) : RecyclerView.ViewHolder(view) {
            val handle: View = view.findViewById(R.id.edit_row_handle)
            val title: TextView = view.findViewById(R.id.edit_row_title)
            val shown: CheckBox = view.findViewById(R.id.edit_row_shown)
        }

        @SuppressLint("ClickableViewAccessibility") // the handle starts a drag; rows stay tappable
        override fun onCreateViewHolder(parent: ViewGroup, viewType: Int): Holder {
            val view = LayoutInflater.from(parent.context)
                .inflate(R.layout.library_edit_row, parent, false)
            return Holder(view).also { holder ->
                holder.handle.setOnTouchListener { _, event ->
                    if (event.actionMasked == MotionEvent.ACTION_DOWN) onHandleDown(holder)
                    false
                }
                holder.shown.setOnCheckedChangeListener { _, checked ->
                    val tab = rows.getOrNull(holder.bindingAdapterPosition)
                        ?: return@setOnCheckedChangeListener
                    if (checked) hidden.remove(tab) else hidden.add(tab)
                }
                view.setOnClickListener { holder.shown.toggle() }
            }
        }

        override fun getItemCount() = rows.size

        override fun onBindViewHolder(holder: Holder, position: Int) {
            val tab = rows[position]
            holder.title.setText(tab.title)
            holder.title.setCompoundDrawablesRelativeWithIntrinsicBounds(tab.icon, 0, 0, 0)
            holder.shown.isChecked = tab !in hidden
        }
    }
}
