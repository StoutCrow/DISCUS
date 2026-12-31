/*
 * DiscForm.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.annotation.SuppressLint
import android.content.Context
import android.content.DialogInterface
import android.view.LayoutInflater
import android.view.WindowManager
import android.widget.ArrayAdapter
import android.widget.AutoCompleteTextView
import android.widget.EditText
import android.widget.Filter
import androidx.annotation.IdRes
import androidx.annotation.StringRes
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.widget.doAfterTextChanged
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Album

/** The three formats side by side; always one of them is chosen. */
internal fun MaterialButtonToggleGroup.offer(chosen: DiscFormat, onChoice: (DiscFormat) -> Unit) {
    check(BUTTONS.getValue(chosen))
    addOnButtonCheckedListener { _, id, on ->
        if (on) BUTTONS.entries.find { it.value == id }?.let { onChoice(it.key) }
    }
}

private val BUTTONS = mapOf(
    DiscFormat.RECORD to R.id.disc_record,
    DiscFormat.CD to R.id.disc_cd,
    DiscFormat.TAPE to R.id.disc_tape
)

/** Asks which album a disc is, with the names of the library to pick from. */
object DiscForm {
    private class Suggestion(val album: Album) {
        val key = toString().filter(Char::isLetterOrDigit).lowercase()

        override fun toString() = listOfNotNull(album.title, album.artist).joinToString(" \u00B7 ")
    }

    /** Finds what was typed anywhere in the names, whatever signs are in between. */
    private class Suggestions(context: Context, private val all: List<Suggestion>) :
        ArrayAdapter<Suggestion>(
            context,
            android.R.layout.simple_list_item_1,
            all.toMutableList()
        ) {
        private val finder = object : Filter() {
            override fun performFiltering(typed: CharSequence?): FilterResults {
                val key = typed?.filter(Char::isLetterOrDigit).toString().lowercase()
                val found = all.filter { key in it.key }.sortedBy { !it.key.startsWith(key) }
                return FilterResults().apply {
                    values = found
                    count = found.size
                }
            }

            override fun publishResults(typed: CharSequence?, results: FilterResults) {
                clear()
                addAll((results.values as? List<*>).orEmpty().filterIsInstance<Suggestion>())
            }
        }

        override fun getFilter() = finder
    }

    @SuppressLint("InflateParams") // a dialog has no parent yet
    fun show(
        context: Context,
        disc: Disc,
        albums: List<Album>,
        @StringRes action: Int,
        onDone: (Disc) -> Unit
    ) {
        val view = LayoutInflater.from(context).inflate(R.layout.disc_form, null)
        fun field(@IdRes id: Int, text: String?) =
            view.findViewById<EditText>(id).apply { setText(text) }

        val album = field(R.id.disc_album, disc.album) as AutoCompleteTextView
        val artist = field(R.id.disc_artist, disc.artist)
        val year = field(R.id.disc_year, disc.year?.toString())
        val barcode = field(R.id.disc_barcode, disc.barcode)
        var format = disc.format
        view.findViewById<MaterialButtonToggleGroup>(R.id.disc_formats)
            .offer(format) { format = it }
        album.setAdapter(Suggestions(context, albums.filter { it.title != null }.map(::Suggestion)))
        album.setOnItemClickListener { parent, _, place, _ ->
            val picked = (parent.getItemAtPosition(place) as Suggestion).album
            album.setText(picked.title, false)
            artist.setText(picked.artist)
            year.setText(picked.year?.takeIf { it > 0 }?.toString())
            // It is filled in now, and the buttons are under the keyboard.
            ViewCompat.getWindowInsetsController(album)?.hide(WindowInsetsCompat.Type.ime())
        }
        val dialog = MaterialAlertDialogBuilder(context)
            .setTitle(R.string.disc_which)
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(action) { _, _ ->
                onDone(
                    disc.copy(
                        format = format,
                        artist = artist.text.toString().trim(),
                        album = album.text.toString().trim(),
                        year = year.text.toString().toIntOrNull()?.takeIf { it > 0 },
                        barcode = barcode.text.toString().filter { it in '0'..'9' }
                            .ifEmpty { null }
                    )
                )
            }
            .create()
        @Suppress("DEPRECATION") // what replaces it needs Android 11
        dialog.window?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE)
        dialog.show()
        val done = dialog.getButton(DialogInterface.BUTTON_POSITIVE)
        done.isEnabled = disc.album.isNotBlank()
        album.doAfterTextChanged { done.isEnabled = !it.isNullOrBlank() }
    }
}
