/*
 * PosterDialog.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.ActivityNotFoundException
import android.content.Intent
import android.view.LayoutInflater
import android.view.View
import android.view.WindowManager
import android.widget.EditText
import androidx.appcompat.app.AlertDialog
import androidx.core.net.toUri
import androidx.core.view.isVisible
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.textfield.TextInputLayout
import java.io.IOException
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.discs.PosterSite
import org.moire.ultrasonic.discs.Posters
import org.moire.ultrasonic.discs.TokenRefusedException
import org.moire.ultrasonic.util.UiUtil.toast
import timber.log.Timber

/** Turns the movie posters on, with the user's own TMDB token, or off. */
class PosterDialog(private val page: Fragment, private val posters: Posters) {
    fun show(isOn: Boolean, onDone: () -> Unit) {
        val view = LayoutInflater.from(page.requireContext())
            .inflate(R.layout.poster_dialog, null, false)
        val field = view.findViewById<TextInputLayout>(R.id.poster_token_field)
        val typed = view.findViewById<EditText>(R.id.poster_token)
        val site = view.findViewById<View>(R.id.poster_site)
        field.isVisible = !isOn
        site.isVisible = !isOn
        site.setOnClickListener { openSite() }
        val dialog = MaterialAlertDialogBuilder(page.requireContext())
            .setTitle(R.string.poster_title)
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(if (isOn) R.string.poster_off else R.string.poster_on, null)
            .create()
        // The token is a kind of password: no picture of it.
        dialog.window?.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        dialog.show()
        val button = dialog.getButton(AlertDialog.BUTTON_POSITIVE)
        button.setOnClickListener {
            page.viewLifecycleOwner.lifecycleScope.launch {
                button.isEnabled = false
                val problem = if (isOn) turnOff() else turnOn(typed.text.toString().trim())
                button.isEnabled = true
                if (problem == null) {
                    dialog.dismiss()
                    onDone()
                } else {
                    field.error = page.getString(problem)
                }
            }
        }
    }

    private suspend fun turnOff(): Int? {
        posters.turnOff()
        return null
    }

    /** What went wrong, or null. */
    private suspend fun turnOn(token: String): Int? {
        if (!PosterSite.isToken(token)) return R.string.poster_not_token
        return try {
            posters.turnOn(token)
            null
        } catch (e: TokenRefusedException) {
            Timber.i(e)
            R.string.poster_refused
        } catch (e: IOException) {
            Timber.i("Posters could not be turned on: %s", e.javaClass.simpleName)
            R.string.poster_failed
        }
    }

    private fun openSite() = try {
        page.startActivity(Intent(Intent.ACTION_VIEW, SITE.toUri()))
    } catch (e: ActivityNotFoundException) {
        Timber.i(e, "No app for the page")
        page.toast(R.string.title_no_store)
    }

    private companion object {
        const val SITE = "https://www.themoviedb.org/settings/api"
    }
}
