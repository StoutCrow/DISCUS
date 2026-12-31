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
import org.moire.ultrasonic.sync.SyncFailure
import org.moire.ultrasonic.sync.SyncJob
import org.moire.ultrasonic.sync.SyncScheduler
import org.moire.ultrasonic.sync.SyncStatus
import org.moire.ultrasonic.sync.SyncStep

/** The line above the mini player that says what is being synced and how far it is. */
class SyncBar(private val activity: ComponentActivity) {
    private val row: View = activity.findViewById(R.id.sync_bar)
    private val text: TextView = activity.findViewById(R.id.sync_bar_text)
    private val bar: LinearProgressIndicator = activity.findViewById(R.id.sync_bar_progress)
    private var running = false
    private var failure: SyncFailure? = null
    private var targetVisible = false

    /** Where the bar at the bottom hides, this one does too. */
    var hidden = false
        set(value) {
            field = value
            place()
        }

    fun start() = activity.lifecycleScope.launch {
        activity.repeatOnLifecycle(Lifecycle.State.STARTED) {
            launch { showWhileRunning() }
            launch { followErrors() }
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
            if (on) {
                row.setOnClickListener(null)
                row.isClickable = false
            } else {
                failure?.let(::showError)
            }
            place()
        }

    private suspend fun followErrors() {
        SyncStatus.lastError.collectLatest { err ->
            failure = err
            if (!running) {
                if (err != null) showError(err) else row.setOnClickListener(null)
                place()
            }
        }
    }

    private fun place() {
        val show = (running || failure != null) && !hidden
        if (show == targetVisible) return
        targetVisible = show
        row.animate().cancel()
        if (show) {
            row.alpha = 0f
            row.isVisible = true
            row.animate()
                .alpha(1f)
                .setDuration(FADE_MS)
                .start()
        } else if (hidden) {
            row.isVisible = false
            row.alpha = 1f
        } else {
            row.animate()
                .alpha(0f)
                .setDuration(FADE_MS)
                .withEndAction {
                    if (!targetVisible) {
                        row.isVisible = false
                        row.alpha = 1f
                    }
                }
                .start()
        }
    }

    private fun show(step: SyncStep) {
        val label = activity.getString(step.stage.label)
        val pct = step.percent
        text.text = when {
            step.total > 0 && pct != null ->
                "${activity.getString(
                    R.string.sync_progress,
                    label,
                    step.done,
                    step.total
                )} ($pct%)"

            step.done > 0 -> activity.getString(R.string.sync_progress_open, label, step.done)

            else -> "$label…"
        }
        bar.isVisible = true
        if (step.total > 0) {
            bar.isIndeterminate = false
            bar.max = step.total
            bar.setProgressCompat(step.done, true)
        } else {
            bar.isIndeterminate = true
        }
    }

    private fun showError(err: SyncFailure) {
        val detail = err.message.takeIf { it.isNotBlank() }?.let { ": $it" }.orEmpty()
        text.text = "Sync failed$detail — Tap to retry"
        bar.isVisible = false
        row.isClickable = true
        row.setOnClickListener { retry(err) }
    }

    private fun retry(err: SyncFailure) {
        SyncStatus.clearFailure(err.job)
        when (err.job) {
            SyncJob.SERVER -> SyncScheduler.scheduleLibrarySync(activity, userStarted = true)
            SyncJob.TAGS -> SyncScheduler.scheduleTagScan(activity)
            SyncJob.CARD -> SyncScheduler.scheduleLibrarySync(activity, userStarted = true)
        }
    }

    private companion object {
        const val EVERY_MS = 200L
        const val LATER_MS = 700L
        const val LINGER_MS = 500L
        const val FADE_MS = 180L
    }
}
