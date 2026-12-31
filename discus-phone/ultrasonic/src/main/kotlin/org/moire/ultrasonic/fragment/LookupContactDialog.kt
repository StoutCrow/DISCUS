/*
 * LookupContactDialog.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.content.Context
import android.view.LayoutInflater
import androidx.appcompat.app.AlertDialog
import androidx.core.widget.doAfterTextChanged
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.textfield.TextInputLayout
import org.moire.ultrasonic.R
import org.moire.ultrasonic.metadata.LookupContact

/** Asks for the [LookupContact]; an empty one turns the lookups off. */
object LookupContactDialog {
    /** Calls [then] at once when there is an address already. */
    fun need(context: Context, then: () -> Unit) {
        if (LookupContact.isSet) then() else ask(context) { if (LookupContact.isSet) then() }
    }

    fun ask(context: Context, onSaved: () -> Unit) {
        val root = LayoutInflater.from(context).inflate(R.layout.lookup_contact, null)
        val box = root.findViewById<TextInputLayout>(R.id.lookup_contact_box)
        val field = checkNotNull(box.editText)
        field.setText(LookupContact.address)
        val dialog = MaterialAlertDialogBuilder(context)
            .setTitle(R.string.lookup_contact_title)
            .setMessage(R.string.lookup_contact_about)
            .setView(root)
            .setPositiveButton(R.string.common_save) { _, _ ->
                LookupContact.address = field.text.toString()
                onSaved()
            }
            .setNegativeButton(R.string.common_cancel, null)
            .show()
        fun check() {
            val text = field.text.toString()
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).isEnabled =
                text.isBlank() || LookupContact.isOk(text)
        }
        check()
        field.doAfterTextChanged { check() }
    }
}
