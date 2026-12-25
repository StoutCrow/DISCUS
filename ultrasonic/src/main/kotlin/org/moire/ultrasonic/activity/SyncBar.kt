/*
 * SyncBar.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.view.View
import android.widget.TextView
import androidx.activity.ComponentActivity
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.google.android.material.progressindicator.LinearProgressIndicator
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.sync.SyncStatus
import org.moire.ultrasonic.sync.SyncStep

/** The line above the mini player that says what is being synced and how far it is. */
class SyncBar(private val activity: ComponentActivity) {
    private val row: View = activity.findViewById(R.id.sync_bar)
    private val text: TextView = activity.findViewById(R.id.sync_bar_text)
    private val bar: LinearProgressIndicator = activity.findViewById(R.id.sync_bar_progress)
    private var running = false

    /** Where the bar at the bottom hides, this one does too. */
    var hidden = false
        set(value) {
            field = value
            place()
        }

    fun start() = activity.lifecycleScope.launch {
        activity.repeatOnLifecycle(Lifecycle.State.STARTED) {
            launch { showWhileRunning() }
            SyncStatus.steps.filterNotNull().conflate().collect {
                show(it)
                delay(EVERY_MS)
            }
        }
    }

    /** What is over in a moment never shows, and one step after another doesn't blink. */
    private suspend fun showWhileRunning() =
        SyncStatus.steps.map { it != null }.distinctUntilChanged().collectLatest { on ->
            delay(if (on) LATER_MS else LINGER_MS)
            running = on
            place()
        }

    private fun place() {
        row.isVisible = running && !hidden
    }

    private fun show(step: SyncStep) {
        val label = activity.getString(step.stage.label)
        text.text = when {
            step.total > 0 ->
                activity.getString(R.string.sync_progress, label, step.done, step.total)

            step.done > 0 -> activity.getString(R.string.sync_progress_open, label, step.done)

            else -> label
        }
        bar.isVisible = step.total > 0
        bar.max = step.total
        bar.setProgressCompat(step.done, false)
    }

    private companion object {
        const val EVERY_MS = 200L
        const val LATER_MS = 700L
        const val LINGER_MS = 500L
    }
}
