/*
 * SmartDownloadRows.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import androidx.lifecycle.lifecycleScope
import androidx.preference.Preference
import androidx.preference.PreferenceFragmentCompat
import androidx.preference.SwitchPreferenceCompat
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.sync.SmartDownloads
import org.moire.ultrasonic.sync.SmartSchedule
import org.moire.ultrasonic.sync.SmartSettings
import org.moire.ultrasonic.util.FormatUtil.formatBytes

/** The rows of smart downloads in the settings. */
class SmartDownloadRows(
    private val page: PreferenceFragmentCompat,
    private val smart: SmartDownloads,
    private val servers: ActiveServerProvider
) {
    private var showing: Job? = null

    fun setUp(downloads: DownloadManager) {
        val switch = page.findPreference<SwitchPreferenceCompat>(SmartSettings.KEY_ON) ?: return
        switch.setOnPreferenceChangeListener { _, on ->
            if (on == true) applySoon() else turnOff(switch)
            on == true
        }
        page.findPreference<Preference>(SmartSettings.KEY_LIMIT)
            ?.setOnPreferenceChangeListener { _, _ ->
                applySoon()
                true
            }
        downloads.observableDownloads.observe(page.viewLifecycleOwner) { showHeld() }
    }

    /** After the new value is stored. */
    private fun applySoon() = page.requireView().post {
        page.context?.let { SmartSchedule.apply(it.applicationContext) }
        showHeld()
    }

    private fun turnOff(switch: SwitchPreferenceCompat) {
        page.viewLifecycleOwner.lifecycleScope.launch {
            val held = withContext(Dispatchers.IO) { smart.held() }
            if (held.songs == 0) return@launch stop(switch)
            MaterialAlertDialogBuilder(page.requireContext())
                .setTitle(R.string.smart_off_title)
                .setMessage(page.getString(R.string.smart_off_question, textOf(held)))
                .setNeutralButton(R.string.common_cancel, null)
                .setNegativeButton(R.string.smart_off_remove) { _, _ ->
                    stop(switch)
                    page.lifecycleScope.launch { smart.removeAll() }.invokeOnCompletion {
                        page.view?.post(::showHeld)
                    }
                }
                .setPositiveButton(R.string.smart_off_keep) { _, _ ->
                    stop(switch)
                    smart.giveAll()
                    showHeld()
                }
                .show()
        }
    }

    private fun stop(switch: SwitchPreferenceCompat) {
        switch.isChecked = false
        SmartSchedule.apply(page.requireContext().applicationContext)
    }

    private fun showHeld() {
        val row = page.findPreference<Preference>(ROW_HELD) ?: return
        if (page.view == null) return
        showing?.cancel()
        showing = page.viewLifecycleOwner.lifecycleScope.launch {
            // A finished song is written down just after it is reported.
            delay(SETTLE_MS)
            val held = withContext(Dispatchers.IO) { smart.held() }
            row.isVisible = SmartSettings.on
            row.summary = when {
                servers.isOffline() -> page.getString(R.string.smart_offline, textOf(held))
                held.songs == 0 -> page.getString(R.string.smart_none)
                else -> textOf(held)
            }
        }
    }

    private fun textOf(held: SmartDownloads.Held) = page.resources
        .getQuantityString(R.plurals.smart_held, held.songs, held.songs, formatBytes(held.bytes))

    private companion object {
        const val ROW_HELD = "smartDownloadsHeldRow"
        const val SETTLE_MS = 300L
    }
}
