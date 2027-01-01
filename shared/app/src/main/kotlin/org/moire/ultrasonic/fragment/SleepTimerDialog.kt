/*
 * SleepTimerDialog.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.content.Context
import android.os.SystemClock
import androidx.appcompat.app.AlertDialog
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.SleepState
import org.moire.ultrasonic.service.SleepTimer

/** The sleep timer choices: 15, 30, 45, 60 minutes, end of the song, and off. */
object SleepTimerDialog {
    fun show(context: Context) {
        val timer = SleepTimer.shared
        val minutes = SleepTimer.OPTIONS_MINUTES
        val labels = minutes.map { context.getString(R.string.sleep_minutes, it) } +
            context.getString(R.string.sleep_end_of_track) +
            listOfNotNull(
                context.getString(R.string.sleep_cancel).takeIf { timer.isActive }
            )
        AlertDialog.Builder(context)
            .setTitle(R.string.sleep_title)
            .setItems(labels.toTypedArray()) { _, which ->
                when {
                    which < minutes.size ->
                        timer.startMinutes(minutes[which], SystemClock.elapsedRealtime())

                    which == minutes.size -> timer.startEndOfTrack()

                    else -> timer.cancel()
                }
            }
            .show()
    }

    /** The countdown line for the player; null when no timer runs. */
    fun label(context: Context, state: SleepState): String? = when (state.mode) {
        SleepTimer.Mode.OFF -> null

        SleepTimer.Mode.MINUTES ->
            context.getString(R.string.sleep_label, SleepTimer.format(state.remainingMs))

        SleepTimer.Mode.END_OF_TRACK -> context.getString(R.string.sleep_label_end)
    }
}
