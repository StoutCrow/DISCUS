/*
 * SyncSettingsFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.View
import android.widget.Toast
import androidx.appcompat.app.AlertDialog
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.navigation.fragment.findNavController
import androidx.preference.CheckBoxPreference
import androidx.preference.ListPreference
import androidx.preference.Preference
import androidx.preference.PreferenceCategory
import androidx.preference.PreferenceFragmentCompat
import androidx.preference.SwitchPreferenceCompat
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ServerSetting
import org.moire.ultrasonic.data.ServerSettingDao
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.fragment.FragmentTitle.setTitle
import org.moire.ultrasonic.sync.SyncFirstRunNotice
import org.moire.ultrasonic.sync.SyncMode
import org.moire.ultrasonic.sync.SyncScheduler
import org.moire.ultrasonic.sync.SyncSettings
import org.moire.ultrasonic.util.Settings

/**
 * The Sync screen: per-server switch and policy, background options, and the preview, pending
 * and undo entry points. Plain preferences, no custom views.
 */
class SyncSettingsFragment : PreferenceFragmentCompat() {
    private val serverDao: ServerSettingDao by inject()
    private val overlay: OverlayDao by inject()

    override fun onCreatePreferences(savedInstanceState: Bundle?, rootKey: String?) {
        setPreferencesFromResource(R.xml.sync_settings, rootKey)
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        setTitle(this, R.string.sync_title)
        findPreference<Preference>("syncPreview")?.setOnPreferenceClickListener {
            findNavController().navigate(R.id.syncPreviewFragment)
            true
        }
        findPreference<Preference>("syncPending")?.setOnPreferenceClickListener {
            findNavController().navigate(R.id.syncPendingFragment)
            true
        }
        findPreference<Preference>("syncUndo")?.setOnPreferenceClickListener {
            findNavController().navigate(R.id.syncUndoFragment)
            true
        }
        findPreference<SwitchPreferenceCompat>(
            SyncSettings.KEY_MIRROR
        )?.setOnPreferenceChangeListener {
                _,
                value
            ->
            // Switching it on is a user action: the first copy starts now, not at the next period.
            if (value == true) {
                view.post {
                    SyncScheduler.scheduleLibrarySync(requireContext(), userStarted = true)
                }
            }
            true
        }
        findPreference<Preference>("syncNow")?.setOnPreferenceClickListener {
            SyncScheduler.scheduleLibrarySync(requireContext(), userStarted = true)
            Toast.makeText(requireContext(), R.string.sync_now_started, Toast.LENGTH_SHORT).show()
            true
        }
        followPending()
        showFirstRunNotice()
        listOf("syncPeriodic", "syncWifiOnly").forEach { key ->
            findPreference<SwitchPreferenceCompat>(key)?.setOnPreferenceChangeListener { _, _ ->
                // Settings are written after this callback returns: apply on the next loop.
                view.post { SyncScheduler.applyPeriodic(requireContext()) }
                true
            }
        }
        findPreference<SwitchPreferenceCompat>("syncReadTags")?.setOnPreferenceChangeListener {
                _,
                value
            ->
            if (value == true) SyncScheduler.scheduleTagScan(requireContext())
            true
        }
        serverDao.loadAllServerSettings().observe(viewLifecycleOwner) { list ->
            showServers(list.sortedBy { it.index })
        }
    }

    private fun showServers(servers: List<ServerSetting>) {
        val group = findPreference<PreferenceCategory>("syncServers") ?: return
        group.removeAll()
        for (server in servers) {
            group.addPreference(
                ListPreference(requireContext()).apply {
                    key = "syncMode_${server.id}"
                    isPersistent = false
                    title = getString(R.string.sync_server_mode, server.name)
                    entries = resources.getStringArray(R.array.sync_mode_names)
                    entryValues = resources.getStringArray(R.array.sync_mode_values)
                    value = server.syncMode
                    summary = "%s"
                    isIconSpaceReserved = false
                    setOnPreferenceChangeListener { _, newValue ->
                        saveServer(server.id) {
                            it.syncMode =
                                SyncMode.parse(newValue as String).name
                        }
                        true
                    }
                }
            )
            group.addPreference(
                CheckBoxPreference(requireContext()).apply {
                    key = "syncMaster_${server.id}"
                    isPersistent = false
                    title = getString(R.string.sync_server_master, server.name)
                    summary = getString(R.string.sync_server_master_summary)
                    isChecked = server.isMaster
                    isIconSpaceReserved = false
                    setOnPreferenceChangeListener { _, newValue ->
                        // Only one master: the others are cleared.
                        saveAll { it.isMaster = (newValue == true && it.id == server.id) }
                        true
                    }
                }
            )
        }
    }

    private fun saveServer(id: Int, change: (ServerSetting) -> Unit) {
        lifecycleScope.launch {
            serverDao.findById(id)?.let {
                change(it)
                serverDao.update(it)
            }
        }
    }

    private fun saveAll(change: (ServerSetting) -> Unit) {
        lifecycleScope.launch {
            val all = serverDao.loadAllServerSettings().value.orEmpty()
            for (item in all) {
                serverDao.findById(item.id)?.let {
                    change(it)
                    serverDao.update(it)
                }
            }
        }
    }

    /** Also counts down while a sync sends them. */
    private fun followPending() {
        val row = findPreference<Preference>("syncPending") ?: return
        row.summary = getString(R.string.sync_pending_summary)
        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                overlay.pendingCounts().collect { row.title = getString(R.string.sync_pending, it) }
            }
        }
    }

    /** Shown once, on the first open of this screen. Nothing is switched on by it. */
    private fun showFirstRunNotice() {
        val notice = SyncFirstRunNotice { Settings.preferences }
        if (!notice.shouldShow()) return
        notice.markShown()
        AlertDialog.Builder(requireContext())
            .setTitle(R.string.sync_first_run_title)
            .setMessage(R.string.sync_first_run_message)
            .setPositiveButton(R.string.sync_first_run_ok, null)
            .show()
    }
}
