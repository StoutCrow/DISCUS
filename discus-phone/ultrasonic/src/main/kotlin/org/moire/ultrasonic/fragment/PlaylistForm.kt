/*
 * PlaylistForm.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.annotation.SuppressLint
import android.content.Context
import android.content.DialogInterface
import android.view.LayoutInflater
import android.view.View
import android.view.WindowManager
import android.widget.CompoundButton
import android.widget.EditText
import androidx.core.view.isVisible
import androidx.core.widget.doAfterTextChanged
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Playlist

/** Asks for a playlist's name and, for one that exists, its comment and who sees it. */
object PlaylistForm {
    /** What the user typed. */
    data class Entry(val name: String, val comment: String, val public: Boolean)

    fun create(context: Context, onSave: (String) -> Unit) = show(context, null) { onSave(it.name) }

    fun edit(context: Context, playlist: Playlist, onSave: (Entry) -> Unit) =
        show(context, playlist, onSave)

    @SuppressLint("InflateParams") // a dialog has no parent yet
    private fun show(context: Context, playlist: Playlist?, onSave: (Entry) -> Unit) {
        val view = LayoutInflater.from(context).inflate(R.layout.update_playlist, null)
        val name = view.findViewById<EditText>(R.id.get_playlist_name)
        val comment = view.findViewById<EditText>(R.id.get_playlist_comment)
        val public = view.findViewById<CompoundButton>(R.id.get_playlist_public)
        name.setText(playlist?.name)
        comment.setText(playlist?.comment)
        public.isChecked = playlist?.public == true
        // Some servers do not say whether a list is public; then it can't be changed either.
        public.isVisible = playlist?.public != null
        view.findViewById<View>(R.id.get_playlist_comment_field).isVisible = playlist != null

        val title = if (playlist == null) R.string.playlist_new else R.string.playlist_update_info
        val action = if (playlist == null) R.string.playlist_create else R.string.common_save
        val dialog = MaterialAlertDialogBuilder(context)
            .setTitle(title)
            .setView(view)
            .setPositiveButton(action) { _, _ ->
                val text = name.text.toString().trim()
                if (text.isNotEmpty()) {
                    onSave(Entry(text, comment.text.toString().trim(), public.isChecked))
                }
            }
            .setNegativeButton(R.string.common_cancel, null)
            .create()
        if (playlist == null) {
            dialog.window
                ?.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_VISIBLE)
        }
        dialog.show()
        name.requestFocus()
        name.setSelection(name.text?.length ?: 0)

        val save = dialog.getButton(DialogInterface.BUTTON_POSITIVE)
        save.isEnabled = !name.text.isNullOrBlank()
        name.doAfterTextChanged { save.isEnabled = !it.isNullOrBlank() }
    }
}
