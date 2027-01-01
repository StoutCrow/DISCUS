/*
 * SettingsFragment.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.ActivityNotFoundException
import android.content.DialogInterface
import android.content.Intent
import android.content.SharedPreferences
import android.content.SharedPreferences.OnSharedPreferenceChangeListener
import android.os.Bundle
import android.provider.SearchRecentSuggestions
import android.view.View
import androidx.annotation.StringRes
import androidx.core.net.toUri
import androidx.core.os.bundleOf
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.navigation.fragment.findNavController
import androidx.preference.EditTextPreference
import androidx.preference.ListPreference
import androidx.preference.Preference
import androidx.preference.PreferenceFragmentCompat
import androidx.preference.PreferenceScreen
import androidx.preference.SwitchPreferenceCompat
import androidx.preference.TwoStatePreference
import java.io.File
import kotlin.math.ceil
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.MainActivity
import org.moire.ultrasonic.activity.UpdateOffer
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.audiofx.SoundOutput
import org.moire.ultrasonic.backup.Backups
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.fragment.FragmentTitle.setTitle
import org.moire.ultrasonic.link.HomeNetwork
import org.moire.ultrasonic.link.PairedDevices
import org.moire.ultrasonic.log.FileLoggerTree
import org.moire.ultrasonic.log.FileLoggerTree.Companion.deleteLogFiles
import org.moire.ultrasonic.log.FileLoggerTree.Companion.getLogFileNumber
import org.moire.ultrasonic.log.FileLoggerTree.Companion.getLogFileSizes
import org.moire.ultrasonic.log.FileLoggerTree.Companion.plantToTimberForest
import org.moire.ultrasonic.log.FileLoggerTree.Companion.uprootFromTimberForest
import org.moire.ultrasonic.lyrics.LyricsDelay
import org.moire.ultrasonic.metadata.LookupContact
import org.moire.ultrasonic.model.ArtistLookupSettings
import org.moire.ultrasonic.provider.SearchSuggestionProvider
import org.moire.ultrasonic.service.AppUpdates
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.sync.SmartDownloads
import org.moire.ultrasonic.truck.TruckList
import org.moire.ultrasonic.util.ConfirmationDialog
import org.moire.ultrasonic.util.Constants
import org.moire.ultrasonic.util.ErrorDialog
import org.moire.ultrasonic.util.FileUtil.albumArtDirectory
import org.moire.ultrasonic.util.FileUtil.ultrasonicDirectory
import org.moire.ultrasonic.util.FormatUtil.formatBytes
import org.moire.ultrasonic.util.HardwarePlayback
import org.moire.ultrasonic.util.InfoDialog
import org.moire.ultrasonic.util.PowerProfile
import org.moire.ultrasonic.util.PowerProfiles
import org.moire.ultrasonic.util.PowerReason
import org.moire.ultrasonic.util.PowerSettings
import org.moire.ultrasonic.util.RecentSearches
import org.moire.ultrasonic.util.RichMotion
import org.moire.ultrasonic.util.RichMotionState
import org.moire.ultrasonic.util.SdCardLibraryScanner
import org.moire.ultrasonic.util.SelectCacheActivityContract
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.Settings.id3TagsEnabled
import org.moire.ultrasonic.util.Settings.preferences
import org.moire.ultrasonic.util.Storage
import org.moire.ultrasonic.util.ThemeSettings
import org.moire.ultrasonic.util.TimeSpanPreference
import org.moire.ultrasonic.util.TimeSpanPreferenceDialogFragmentCompat
import org.moire.ultrasonic.util.UiMode
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.view.FeatureTour
import timber.log.Timber

/**
 * Shows main app settings.
 */
@Suppress("TooManyFunctions")
class SettingsFragment :
    PreferenceFragmentCompat(),
    OnSharedPreferenceChangeListener {
    private val downloadManager: DownloadManager by inject()
    private val pairedDevices: PairedDevices by inject()
    private val appUpdates: AppUpdates by inject()
    private val smartDownloads: SmartDownloads by inject()
    private val truck: TruckList by inject()
    private val activeServerProvider: ActiveServerProvider by inject()
    private val savedCopies: Backups by inject()
    private val backupRows = BackupRows(this) { savedCopies }
    private var theme: ListPreference? = null
    private var cacheLocation: Preference? = null
    private var showArtistPicture: TwoStatePreference? = null
    private var resumeOnBluetoothDevice: Preference? = null
    private var pauseOnBluetoothDevice: Preference? = null
    private var debugLogToFile: TwoStatePreference? = null
    private var customCacheLocation: TwoStatePreference? = null
    private var clearImageCache: Preference? = null

    override fun onCreatePreferences(savedInstanceState: Bundle?, rootKey: String?) {
        setPreferencesFromResource(R.xml.settings, rootKey)
    }

    /** A topic opens as a page of its own; the first page stays behind it. */
    override fun onNavigateToScreen(preferenceScreen: PreferenceScreen) {
        findNavController().navigate(
            R.id.settingsPageFragment,
            bundleOf(ARG_PREFERENCE_ROOT to preferenceScreen.key)
        )
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        setTitle(this, preferenceScreen.title)
        theme = findPreference(getString(R.string.setting_key_theme))
        resumeOnBluetoothDevice =
            findPreference(getString(R.string.setting_key_resume_on_bluetooth_device))
        pauseOnBluetoothDevice =
            findPreference(getString(R.string.setting_key_pause_on_bluetooth_device))
        debugLogToFile = findPreference(getString(R.string.setting_key_debug_log_to_file))
        showArtistPicture = findPreference(getString(R.string.setting_key_show_artist_picture))
        customCacheLocation = findPreference(getString(R.string.setting_key_custom_cache_location))
        cacheLocation = findPreference(getString(R.string.setting_key_cache_location))
        clearImageCache = findPreference(getString(R.string.setting_key_clear_image_cache))

        findPreference<Preference>(getString(R.string.setting_key_sd_card_permission))
            ?.setOnPreferenceClickListener {
                SdCardLibraryScanner.openAppSettings(requireContext())
                true
            }

        setupDrawerRows()
        setupLyricsAndLookups()
        IconColourRow(this).setUp()
        backupRows.setUp()
        SmartDownloadRows(this, smartDownloads, activeServerProvider).setUp(downloadManager)
        TruckRows(this, truck).setUp(downloadManager)

        findPreference<Preference>("syncOpen")?.setOnPreferenceClickListener {
            findNavController()
                .navigate(R.id.syncSettingsFragment)
            true
        }

        setupClearSearchPreference()
        setupClearImageCachePreference()
        setupCacheLocationPreference()
        setupBluetoothDevicePreferences()
        updateCustomPreferences()

        // The heavy animations depend on the mode and on the battery, which can change meanwhile.
        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                RichMotion.states.collect {
                    updatePreferenceSummaries(RichMotion.KEY)
                    updatePowerStatus()
                }
            }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        // Get all setting keys and populate the summaries
        Settings.getAllKeys().forEach {
            updatePreferenceSummaries(it)
        }
        // The mode has a two-line summary even before it was ever changed.
        updatePreferenceSummaries(getString(R.string.setting_key_ui_mode))
        updatePreferenceSummaries(PowerSettings.KEY_PROFILE)
        updatePreferenceSummaries("swipe_song_right")
        updatePreferenceSummaries("swipe_song_left")
        updatePreferenceSummaries(RichMotion.KEY)
        updatePreferenceSummaries("album_grid_columns")

        updateCustomPreferences()
    }

    override fun onResume() {
        super.onResume()
        preferences.registerOnSharedPreferenceChangeListener(this)
        updatePowerStatus()
        // A widget may have been added since.
        WidgetRow(this).setUp()
        // Only offered while the permission is missing; rechecked on return from Android settings.
        findPreference<Preference>(getString(R.string.setting_key_sd_card_permission))
            ?.isVisible = !SdCardLibraryScanner.hasPermission(requireContext())
    }

    override fun onPause() {
        super.onPause()
        preferences.unregisterOnSharedPreferenceChangeListener(this)
    }

    override fun onSharedPreferenceChanged(sharedPreferences: SharedPreferences?, key: String?) {
        if (key == null || sharedPreferences == null) return

        Timber.d("Preference changed: %s", key)
        updateCustomPreferences()

        updatePreferenceSummaries(key)

        when (key) {
            PowerSettings.KEY_PROFILE, PowerSettings.KEY_AUTO -> {
                updatePowerStatus()
                updatePreferenceSummaries(RichMotion.KEY)
            }

            getString(R.string.setting_key_hide_media) -> {
                setHideMedia(sharedPreferences.getBoolean(key, false))
            }

            getString(R.string.setting_key_debug_log_to_file) -> {
                setDebugLogToFile(sharedPreferences.getBoolean(key, false))
            }

            getString(R.string.setting_key_id3_tags) -> {
                val enabled = sharedPreferences.getBoolean(key, false)
                showArtistPicture?.isEnabled = enabled
            }

            getString(R.string.setting_key_theme),
            ThemeSettings.KEY_ACCENT,
            ThemeSettings.KEY_COVER_COLOURS -> {
                UltrasonicBus.publishThemeChanged()
            }

            // Turned back on: the library may ask for the permission once more.
            getString(R.string.setting_key_scan_sd_card) -> {
                if (Settings.scanSdCardEnabled) Settings.sdCardPermissionAsked = false
            }

            getString(R.string.setting_key_custom_cache_location) -> {
                if (Settings.customCacheLocation) {
                    selectCacheLocation()
                } else {
                    if (Settings.cacheLocationUri != "") setCacheLocation("")
                    setupCacheLocationPreference()
                }
            }
        }
    }

    /** The profile in force, which the auto rules may lower below the chosen one, and why. */
    private fun updatePowerStatus() {
        val resolution = PowerProfiles.resolution()
        val name = getString(
            when (resolution.profile) {
                PowerProfile.PERFORMANCE -> R.string.settings_power_performance
                PowerProfile.BALANCED -> R.string.settings_power_balanced
                PowerProfile.BATTERY_SAVER -> R.string.settings_power_saver
            }
        )
        val reason = when (resolution.reason) {
            PowerReason.CHOSEN -> R.string.settings_power_reason_chosen
            PowerReason.SYSTEM_SAVER -> R.string.settings_power_reason_system
            PowerReason.LOW_BATTERY -> R.string.settings_power_reason_battery
            PowerReason.THERMAL -> R.string.settings_power_reason_thermal
        }
        findPreference<Preference>("power_status")?.summary = getString(reason, name)
    }

    /**
     * Update preference summaries to reflect the current select item (or entered text) in the UI
     *
     * @param key: The key of the preference to update
     */
    private fun updatePreferenceSummaries(key: String) {
        try {
            when (val pref: Preference? = findPreference(key)) {
                is ListPreference -> {
                    pref.summary = when (key) {
                        getString(R.string.setting_key_ui_mode) -> uiModeSummary(pref)
                        RichMotion.KEY -> richMotionSummary(pref)
                        else -> pref.entry
                    }
                }

                is EditTextPreference -> {
                    pref.summary = pref.text
                }

                is TimeSpanPreference -> {
                    pref.summary = pref.text
                }
            }
        } catch (ignored: Exception) {
            // If we have updated a ListPreferences possible values, and the user has now an
            // impossible value, getEntry() will throw an Exception.
        }
    }

    private fun setupLyricsAndLookups() {
        findPreference<Preference>("lookup_contact")?.apply {
            fun tell() {
                summary = LookupContact.address
                    .ifEmpty { context.getString(R.string.lookup_contact_none) }
            }
            tell()
            setOnPreferenceClickListener {
                LookupContactDialog.ask(context, ::tell)
                true
            }
            findPreference<SwitchPreferenceCompat>(ArtistLookupSettings.KEY)
                ?.setOnPreferenceChangeListener { switch, on ->
                    if (on != true || LookupContact.isSet) return@setOnPreferenceChangeListener true
                    LookupContactDialog.need(context) {
                        (switch as SwitchPreferenceCompat).isChecked = true
                        tell()
                    }
                    false
                }
        }
        findPreference<Preference>("lyrics_delay")?.apply {
            fun tell() {
                val output = SoundOutput.current(context)
                val late = LyricsDelay.text(context, LyricsDelay.of(output))
                summary =
                    context.getString(R.string.lyrics_delay_summary, output.title(context), late)
            }
            tell()
            setOnPreferenceClickListener {
                LyricsDelaySheet.show(context, ::tell)
                true
            }
        }
    }

    /** Servers, About and Exit: the rows that used to live in the side drawer. */
    private fun setupDrawerRows() {
        val nav = findNavController()
        findPreference<Preference>("openServers")?.apply {
            summary = activeServerProvider.getActiveServer().name
            setOnPreferenceClickListener {
                nav.navigate(R.id.serverSelectorFragment)
                true
            }
        }
        findPreference<Preference>("linkedDevices")?.apply {
            isVisible = HomeNetwork.allowed
            setOnPreferenceClickListener {
                (activity as? MainActivity)?.devicePairing?.open()
                true
            }
            viewLifecycleOwner.lifecycleScope.launch {
                pairedDevices.all.collect { list ->
                    summary = if (list.isEmpty()) {
                        getString(R.string.link_summary_none)
                    } else {
                        getString(R.string.link_summary_some, list.joinToString { it.name })
                    }
                }
            }
        }
        findPreference<Preference>("updateReady")?.apply {
            viewLifecycleOwner.lifecycleScope.launch {
                appUpdates.ready.collect { update ->
                    isVisible = update != null
                    val main = activity as? MainActivity
                    if (update == null || main == null) return@collect
                    summary = UpdateOffer.about(main, update)
                    setOnPreferenceClickListener {
                        main.updateOffer.open(update)
                        true
                    }
                }
            }
        }
        findPreference<Preference>("car_dream")?.setOnPreferenceClickListener {
            openScreenSavers()
            true
        }
        findPreference<Preference>("featureTour")?.setOnPreferenceClickListener {
            FeatureTour.replay()
            if (!nav.popBackStack(R.id.mainFragment, false)) nav.navigate(R.id.mainFragment)
            true
        }
        findPreference<Preference>("originsCredits")?.setOnPreferenceClickListener {
            com.google.android.material.dialog.MaterialAlertDialogBuilder(requireContext())
                .setTitle(R.string.about_origins_title)
                .setMessage(R.string.about_origins_text)
                .setPositiveButton(android.R.string.ok, null)
                .setNeutralButton(R.string.menu_about) { _, _ ->
                    nav.navigate(R.id.aboutFragment)
                }
                .show()
            true
        }
        findPreference<Preference>("openAbout")?.setOnPreferenceClickListener {
            nav.navigate(R.id.aboutFragment)
            true
        }
        findPreference<Preference>("openEqualizer")?.setOnPreferenceClickListener {
            nav.navigate(R.id.equalizerFragment)
            true
        }
        findPreference<Preference>("openExit")?.setOnPreferenceClickListener {
            (activity as? MainActivity)?.exitApp()
            true
        }
    }

    private fun openScreenSavers() {
        try {
            startActivity(Intent(android.provider.Settings.ACTION_DREAM_SETTINGS))
        } catch (none: ActivityNotFoundException) {
            Timber.i(none, "No screen savers on this phone")
            toast(R.string.car_dream_none, context = requireContext())
        }
    }

    /** The choice, and whether the heavy animations run right now or why they don't. */
    private fun richMotionSummary(pref: ListPreference): String {
        val now = when (RichMotion.state()) {
            RichMotionState.ON -> R.string.settings_rich_motion_on
            RichMotionState.SIMPLE_MODE -> R.string.settings_rich_motion_simple
            RichMotionState.TURNED_OFF -> return pref.entry.toString()
            RichMotionState.ANDROID_OFF -> R.string.settings_rich_motion_android
            RichMotionState.SAVING_POWER -> R.string.settings_rich_motion_power
            RichMotionState.WEAK_PHONE -> R.string.settings_rich_motion_weak
        }
        return "${pref.entry}\n${getString(now)}"
    }

    /** The mode name, and its one-line hint underneath. */
    private fun uiModeSummary(pref: ListPreference): String {
        val hint = if (UiMode.parse(pref.value) == UiMode.COMPLEX) {
            R.string.settings_ui_mode_complex_hint
        } else {
            R.string.settings_ui_mode_simple_hint
        }
        return "${pref.entry}\n${getString(hint)}"
    }

    override fun onDisplayPreferenceDialog(preference: Preference) {
        if (preference is TimeSpanPreference) {
            val dialogFragment = TimeSpanPreferenceDialogFragmentCompat()
            val bundle = Bundle(1)
            bundle.putString("key", preference.key)
            dialogFragment.arguments = bundle
            @Suppress("DEPRECATION") // Their own super class uses this call :shrug:
            dialogFragment.setTargetFragment(this, 0)
            dialogFragment.show(
                this.parentFragmentManager,
                "androidx.preference.PreferenceFragment.DIALOG"
            )
        } else {
            super.onDisplayPreferenceDialog(preference)
        }
    }

    private fun setupCacheLocationPreference() {
        if (!Settings.customCacheLocation) {
            cacheLocation?.isVisible = false
            return
        }

        cacheLocation?.isVisible = true
        val uri = Settings.cacheLocationUri.toUri()
        cacheLocation?.summary = uri.path
        cacheLocation?.onPreferenceClickListener = Preference.OnPreferenceClickListener {
            selectCacheLocation()
            true
        }
    }

    private fun selectCacheLocation() {
        // Start the activity to pick a directory using the system's file picker.
        selectCacheActivityContract.launch(Settings.cacheLocationUri)
    }

    // Custom activity result contract
    private val selectCacheActivityContract =
        registerForActivityResult(SelectCacheActivityContract()) { uri ->
            // parseResult will return the chosen path as an Uri
            if (uri != null) {
                val contentResolver = UApp.applicationContext().contentResolver
                contentResolver.takePersistableUriPermission(uri, RW_FLAG)
                setCacheLocation(uri.toString())
                setupCacheLocationPreference()
            } else {
                ErrorDialog.Builder(requireContext())
                    .setMessage(R.string.settings_cache_location_error)
                    .show()
                if (Settings.cacheLocationUri == "") {
                    Settings.customCacheLocation = false
                    customCacheLocation?.isChecked = false
                    setupCacheLocationPreference()
                }
            }
        }

    private fun setupBluetoothDevicePreferences() {
        val resumeSetting = Settings.resumeOnBluetoothDevice
        val pauseSetting = Settings.pauseOnBluetoothDevice
        resumeOnBluetoothDevice?.summary = bluetoothDevicePreferenceToString(resumeSetting)
        pauseOnBluetoothDevice?.summary = bluetoothDevicePreferenceToString(pauseSetting)
        resumeOnBluetoothDevice?.onPreferenceClickListener =
            Preference.OnPreferenceClickListener {
                showBluetoothDevicePreferenceDialog(
                    R.string.settings_playback_resume_on_bluetooth_device,
                    Settings.resumeOnBluetoothDevice
                ) { choice: Int ->
                    Settings.resumeOnBluetoothDevice = choice
                    resumeOnBluetoothDevice?.summary = bluetoothDevicePreferenceToString(choice)
                }
                true
            }
        pauseOnBluetoothDevice?.onPreferenceClickListener =
            Preference.OnPreferenceClickListener {
                showBluetoothDevicePreferenceDialog(
                    R.string.settings_playback_pause_on_bluetooth_device,
                    Settings.pauseOnBluetoothDevice
                ) { choice: Int ->
                    Settings.pauseOnBluetoothDevice = choice
                    pauseOnBluetoothDevice?.summary = bluetoothDevicePreferenceToString(choice)
                }
                true
            }
    }

    private fun showBluetoothDevicePreferenceDialog(
        @StringRes title: Int,
        defaultChoice: Int,
        onChosen: (Int) -> Unit
    ) {
        val choice = intArrayOf(defaultChoice)
        ConfirmationDialog.Builder(requireContext()).setTitle(title)
            .setSingleChoiceItems(
                R.array.bluetoothDeviceSettingNames,
                defaultChoice
            ) { _: DialogInterface?, i: Int -> choice[0] = i }
            .setNegativeButton(R.string.common_cancel) { dialogInterface: DialogInterface, _: Int ->
                dialogInterface.cancel()
            }
            .setPositiveButton(R.string.common_ok) { dialogInterface: DialogInterface, _: Int ->
                onChosen(choice[0])
                dialogInterface.dismiss()
            }
            .create().show()
    }

    private fun bluetoothDevicePreferenceToString(preferenceValue: Int): String =
        when (preferenceValue) {
            Constants.PREFERENCE_VALUE_ALL -> {
                getString(R.string.settings_playback_bluetooth_all)
            }

            Constants.PREFERENCE_VALUE_A2DP -> {
                getString(R.string.settings_playback_bluetooth_a2dp)
            }

            Constants.PREFERENCE_VALUE_DISABLED -> {
                getString(R.string.settings_playback_bluetooth_disabled)
            }

            else -> ""
        }

    private fun setupClearSearchPreference() {
        val clearSearchPreference =
            findPreference<Preference>(getString(R.string.setting_key_clear_search_history))
        if (clearSearchPreference != null) {
            clearSearchPreference.onPreferenceClickListener =
                Preference.OnPreferenceClickListener {
                    val suggestions = SearchRecentSuggestions(
                        activity,
                        SearchSuggestionProvider.AUTHORITY,
                        SearchSuggestionProvider.MODE
                    )
                    suggestions.clearHistory()
                    RecentSearches.clear()
                    toast(R.string.settings_search_history_cleared)
                    false
                }
        }
    }

    private fun setupClearImageCachePreference() {
        val clearImagePreference =
            findPreference<Preference>(getString(R.string.setting_key_clear_image_cache))
        if (clearImagePreference != null) {
            val cacheSize = getImageCacheSize()
            clearImagePreference.summary =
                getString(R.string.settings_clear_image_cache_summary, cacheSize)
            clearImagePreference.onPreferenceClickListener =
                Preference.OnPreferenceClickListener {
                    ConfirmationDialog.Builder(requireContext())
                        .setMessage(R.string.settings_clear_image_cache_confirm)
                        .setNegativeButton(R.string.common_cancel) { dIf: DialogInterface, _: Int ->
                            dIf.cancel()
                        }
                        .setPositiveButton(R.string.common_ok) { _: DialogInterface, _: Int ->
                            clearImageCache()
                        }
                        .create().show()
                    false
                }
        }
    }

    private fun getImageCacheSize(): String {
        val albumArtDir = albumArtDirectory
        if (!albumArtDir.exists()) return "0 B"

        var totalSize = 0L
        albumArtDir.walkTopDown().forEach { file ->
            if (file.isFile) {
                totalSize += file.length()
            }
        }
        return formatBytes(totalSize)
    }

    private fun clearImageCache() {
        val albumArtDir = albumArtDirectory
        if (!albumArtDir.exists()) {
            toast(R.string.settings_clear_image_cache_cleared)
            return
        }

        var deletedCount = 0
        albumArtDir.walkTopDown().forEach { file ->
            if (file.isFile && file.delete()) {
                deletedCount++
            }
        }
        Timber.i("Deleted %d image cache files", deletedCount)
        clearImageCache?.summary = getString(R.string.settings_clear_image_cache_summary, "0 B")
        toast(R.string.settings_clear_image_cache_cleared)
    }

    private fun updateCustomPreferences() {
        if (debugLogToFile?.isChecked == true) {
            debugLogToFile?.summary = getString(
                R.string.settings_debug_log_path,
                ultrasonicDirectory,
                FileLoggerTree.FILENAME
            )
        } else {
            debugLogToFile?.summary = ""
        }

        showArtistPicture?.isEnabled = id3TagsEnabled

        findPreference<Preference>(getString(R.string.setting_key_hardware_offload))?.setSummary(
            if (HardwarePlayback.heldBack) {
                R.string.settings_use_hw_offload_held
            } else {
                R.string.settings_use_hw_offload_description
            }
        )
    }

    private fun setHideMedia(hide: Boolean) {
        // TODO this only hides the media files in the Ultrasonic dir and not in the music cache
        val nomediaDir = File(ultrasonicDirectory, ".nomedia")
        if (hide && !nomediaDir.exists()) {
            if (!nomediaDir.mkdir()) {
                Timber.w("Failed to create %s", nomediaDir)
            }
        } else if (nomediaDir.exists()) {
            if (!nomediaDir.delete()) {
                Timber.w("Failed to delete %s", nomediaDir)
            }
        }
        toast(R.string.settings_hide_media_toast, false)
    }

    private fun setCacheLocation(path: String) {
        if (path != "") {
            val uri = path.toUri()
            cacheLocation?.summary = uri.path ?: ""
        }

        Settings.cacheLocationUri = path

        // Clear download queue.
        downloadManager.clearDownloads()
        Storage.reset()
        Storage.checkForErrorsWithCustomRoot()
    }

    private fun setDebugLogToFile(writeLog: Boolean) {
        if (writeLog) {
            plantToTimberForest()
            Timber.i("Enabled debug logging to file")
        } else {
            uprootFromTimberForest()
            Timber.i("Disabled debug logging to file")
            val fileNum = getLogFileNumber()
            val fileSize = getLogFileSizes()
            val message = getString(
                R.string.settings_debug_log_summary,
                fileNum.toString(),
                ceil(fileSize.toDouble() / 1000 / 1000).toString(),
                ultrasonicDirectory
            )
            val keep = R.string.settings_debug_log_keep
            val delete = R.string.settings_debug_log_delete
            ConfirmationDialog.Builder(requireContext())
                .setMessage(message)
                .setNegativeButton(keep) { dIf: DialogInterface, _: Int ->
                    dIf.cancel()
                }
                .setPositiveButton(delete) { dIf: DialogInterface, _: Int ->
                    deleteLogFiles()
                    Timber.i("Deleted debug log files")
                    dIf.dismiss()
                    InfoDialog.Builder(requireContext())
                        .setMessage(R.string.settings_debug_log_deleted)
                        .setPositiveButton(R.string.common_ok) { dIf2: DialogInterface, _: Int ->
                            dIf2.dismiss()
                        }
                        .create().show()
                }
                .create().show()
        }
    }

    companion object {
        const val RW_FLAG = Intent.FLAG_GRANT_READ_URI_PERMISSION or
            Intent.FLAG_GRANT_WRITE_URI_PERMISSION
        const val PERSISTABLE_FLAG = Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION
    }
}
