/*
 * UpdateOffer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.text.format.DateUtils
import android.view.View
import androidx.activity.ComponentActivity
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.snackbar.Snackbar
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.aboveBottomBar
import org.moire.ultrasonic.service.AppUpdate
import org.moire.ultrasonic.service.AppUpdates
import org.moire.ultrasonic.util.DocumentUpdateFolder
import org.moire.ultrasonic.util.FormatUtil.formatBytes
import org.moire.ultrasonic.util.LongSetting

/** Says once that a new version lies ready; after that it waits in the settings. */
class UpdateOffer(private val activity: ComponentActivity, private val updates: AppUpdates) {
    private var told by LongSetting("update_told", 0)

    fun start(root: View) = activity.lifecycleScope.launch {
        activity.repeatOnLifecycle(Lifecycle.State.STARTED) {
            launch { updates.look() }
            updates.ready.filterNotNull().collect { update ->
                if (update.builtAt <= told) return@collect
                told = update.builtAt
                Snackbar.make(root, R.string.update_ready, Snackbar.LENGTH_LONG)
                    .setAction(R.string.update_show) { open(update) }
                    .aboveBottomBar(activity)
                    .show()
            }
        }
    }

    /** Discus may not install anything itself: the Files app does, after a tap there. */
    fun open(update: AppUpdate) {
        MaterialAlertDialogBuilder(activity)
            .setTitle(R.string.update_ready)
            .setMessage(
                "${about(
                    activity,
                    update
                )}\n\n${activity.getString(R.string.update_how, update.file)}"
            )
            .setPositiveButton(R.string.update_open) { _, _ -> showFolder() }
            .setNegativeButton(R.string.common_cancel, null)
            .show()
    }

    private fun showFolder() {
        val folder = DocumentUpdateFolder.picked(activity) ?: return
        activity.lifecycleScope.launch {
            val shown = withContext(Dispatchers.IO) { folder.show() }
            if (!shown) {
                MaterialAlertDialogBuilder(activity)
                    .setMessage(R.string.update_no_files_app)
                    .setPositiveButton(R.string.common_ok, null)
                    .show()
            }
        }
    }

    companion object {
        fun about(activity: ComponentActivity, update: AppUpdate): String = activity.getString(
            R.string.update_about,
            DateUtils.formatDateTime(
                activity,
                TimeUnit.SECONDS.toMillis(update.builtAt),
                DateUtils.FORMAT_SHOW_DATE or DateUtils.FORMAT_SHOW_TIME or
                    DateUtils.FORMAT_ABBREV_MONTH
            ),
            formatBytes(update.size)
        )
    }
}
