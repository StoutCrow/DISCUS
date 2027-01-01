/*
 * DevicePairing.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.content.Intent
import android.view.LayoutInflater
import android.widget.EditText
import androidx.fragment.app.FragmentActivity
import androidx.lifecycle.lifecycleScope
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.snackbar.Snackbar
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.aboveBottomBar
import org.moire.ultrasonic.link.DeviceLink
import org.moire.ultrasonic.link.DeviceLink.PairResult
import org.moire.ultrasonic.link.PairLink
import org.moire.ultrasonic.link.PairedDevice
import org.moire.ultrasonic.link.PairedDevices

/** Pairs this phone with a PC, by the link the camera reads there or a pasted one. */
class DevicePairing(
    private val activity: FragmentActivity,
    private val link: DeviceLink,
    private val devices: PairedDevices
) {
    /** True when the app was opened by a pairing link. */
    fun onIntent(intent: Intent?): Boolean {
        val uri = intent?.data
        if (!PairLink.isPairLink(uri)) return false
        // Turning the screen must not ask again.
        intent?.data = null
        ask(PairLink.parse("$uri"))
        return true
    }

    /** The page in the settings. */
    fun open() {
        val paired = devices.all.value
        if (paired.isEmpty()) return enter()
        MaterialAlertDialogBuilder(activity)
            .setTitle(R.string.link_title)
            .setItems(paired.map { it.name }.toTypedArray()) { _, which -> unpair(paired[which]) }
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.link_add) { _, _ -> enter() }
            .show()
    }

    private fun unpair(device: PairedDevice) {
        MaterialAlertDialogBuilder(activity)
            .setMessage(activity.getString(R.string.link_remove_question, device.name))
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.link_remove) { _, _ -> devices.remove(device.id) }
            .show()
    }

    private fun enter() {
        val view = LayoutInflater.from(activity).inflate(R.layout.pair_device, null)
        val field = view.findViewById<EditText>(R.id.pair_device_link)
        MaterialAlertDialogBuilder(activity)
            .setTitle(R.string.link_title)
            .setMessage(R.string.link_explained)
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.link_pair) { _, _ -> ask(PairLink.parse("${field.text}")) }
            .show()
    }

    private fun ask(pairLink: PairLink?) {
        if (pairLink == null) return say(activity.getString(R.string.link_bad))
        MaterialAlertDialogBuilder(activity)
            .setTitle(R.string.link_title)
            .setMessage(activity.getString(R.string.link_question, pairLink.name))
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.link_pair) { _, _ -> pair(pairLink) }
            .show()
    }

    private fun pair(pairLink: PairLink) {
        val waiting = MaterialAlertDialogBuilder(activity)
            .setMessage(activity.getString(R.string.link_waiting, pairLink.name))
            .setNegativeButton(R.string.common_cancel) { dialog, _ -> dialog.cancel() }
            .show()
        waiting.setCanceledOnTouchOutside(false)
        val job = activity.lifecycleScope.launch {
            val result = try {
                link.pair(pairLink)
            } finally {
                waiting.dismiss()
            }
            say(activity.getString(textOf(result), pairLink.name))
        }
        waiting.setOnCancelListener { job.cancel() }
    }

    private fun textOf(result: PairResult) = when (result) {
        PairResult.PAIRED -> R.string.link_paired
        PairResult.DECLINED -> R.string.link_declined
        PairResult.EXPIRED -> R.string.link_expired
        PairResult.UNREACHABLE -> R.string.link_unreachable
        PairResult.NOT_KEPT -> R.string.link_not_kept
    }

    private fun say(text: String) {
        Snackbar.make(activity.findViewById(R.id.navigation_content), text, SHOWN_MS)
            .setTextMaxLines(MAX_LINES)
            .aboveBottomBar(activity)
            .show()
    }

    private companion object {
        const val SHOWN_MS = 6_000
        const val MAX_LINES = 4
    }
}
