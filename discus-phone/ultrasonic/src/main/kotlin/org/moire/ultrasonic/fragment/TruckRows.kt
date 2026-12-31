/*
 * TruckRows.kt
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
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.truck.TruckItem
import org.moire.ultrasonic.truck.TruckList
import org.moire.ultrasonic.truck.TruckSchedule
import org.moire.ultrasonic.truck.TruckSettings
import org.moire.ultrasonic.util.FormatUtil.formatBytes

/** The rows of the truck list in the settings. */
class TruckRows(private val page: PreferenceFragmentCompat, private val truck: TruckList) {
    private var showing: Job? = null
    private var items: List<Pair<TruckItem, Int>> = emptyList()

    fun setUp(downloads: DownloadManager) {
        val switch = page.findPreference<SwitchPreferenceCompat>(TruckSettings.KEY_ON) ?: return
        switch.setOnPreferenceChangeListener { _, on ->
            if (on == true) checkSoon() else turnOff(switch)
            on == true
        }
        page.findPreference<Preference>(ROW_HELD)?.setOnPreferenceClickListener {
            showItems()
            true
        }
        downloads.observableDownloads.observe(page.viewLifecycleOwner) { show() }
    }

    /** After the new value is stored. */
    private fun checkSoon() = page.requireView().post {
        page.context?.let { TruckSchedule.onOpen(it.applicationContext) }
        show()
    }

    private fun turnOff(switch: SwitchPreferenceCompat) {
        page.viewLifecycleOwner.lifecycleScope.launch {
            val bytes = withContext(Dispatchers.IO) { truck.bytes() }
            if (bytes == 0L) return@launch stop(switch, keepSongs = true)
            MaterialAlertDialogBuilder(page.requireContext())
                .setTitle(R.string.truck_off_title)
                .setMessage(page.getString(R.string.truck_off_question, formatBytes(bytes)))
                .setNeutralButton(R.string.common_cancel) { _, _ -> switch.isChecked = true }
                .setNegativeButton(R.string.smart_off_remove) { _, _ -> stop(switch, false) }
                .setPositiveButton(R.string.smart_off_keep) { _, _ -> stop(switch, true) }
                .setOnCancelListener { switch.isChecked = true }
                .show()
        }
    }

    private fun stop(switch: SwitchPreferenceCompat, keepSongs: Boolean) {
        switch.isChecked = false
        val context = page.requireContext().applicationContext
        TruckSchedule.stop(context)
        page.lifecycleScope.launch {
            truck.end(keepSongs)
            // So that the PC hears that it is off.
            TruckSchedule.checkNow(context)
            show()
        }
    }

    private fun show() {
        val row = page.findPreference<Preference>(ROW_HELD) ?: return
        if (page.view == null) return
        showing?.cancel()
        showing = page.viewLifecycleOwner.lifecycleScope.launch {
            // A finished song is written down just after it is reported.
            delay(SETTLE_MS)
            val (all, bytes) = withContext(Dispatchers.IO) { truck.items() to truck.bytes() }
            items = all
            row.isVisible = TruckSettings.on
            row.summary = when {
                HistorySharing.folder.isEmpty() -> page.getString(R.string.truck_no_folder)

                all.isEmpty() -> page.getString(R.string.truck_none)

                else -> page.getString(
                    R.string.truck_ready,
                    all.sumOf { it.second },
                    all.sumOf { it.first.songs.size },
                    formatBytes(bytes)
                )
            }
        }
    }

    private fun showItems() {
        if (items.isEmpty()) return
        val lines = items.map { (item, ready) ->
            if (item.notFound) {
                page.getString(R.string.truck_not_found, item.name)
            } else {
                page.getString(R.string.truck_item, item.name, ready, item.songs.size)
            }
        }
        MaterialAlertDialogBuilder(page.requireContext())
            .setTitle(R.string.truck_title)
            .setItems(lines.toTypedArray(), null)
            .setPositiveButton(R.string.common_ok, null)
            .show()
    }

    private companion object {
        const val ROW_HELD = "truckListRow"
        const val SETTLE_MS = 300L
    }
}
