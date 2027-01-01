/*
 * QueueUndo.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.view.View
import androidx.activity.ComponentActivity
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.google.android.material.snackbar.Snackbar
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.aboveBottomBar
import org.moire.ultrasonic.service.QueueReplacer

/** Offers the old queue back for a while after another device's took its place. */
class QueueUndo(private val activity: ComponentActivity, private val replacer: QueueReplacer) {
    fun start(root: View) = activity.lifecycleScope.launch {
        activity.repeatOnLifecycle(Lifecycle.State.STARTED) {
            replacer.before.collect { before -> before?.let { show(root, it) } }
        }
    }

    private fun show(root: View, before: QueueReplacer.Before) {
        Snackbar.make(root, activity.getString(R.string.link_taken, before.from), SHOWN_MS)
            .setAction(R.string.swipe_undo) {
                activity.lifecycleScope.launch { replacer.undo() }
            }
            .addCallback(object : Snackbar.Callback() {
                override fun onDismissed(bar: Snackbar?, event: Int) {
                    if (event != DISMISS_EVENT_ACTION) replacer.forget(before)
                }
            })
            .aboveBottomBar(activity)
            .show()
    }

    private companion object {
        const val SHOWN_MS = 12_000
    }
}
