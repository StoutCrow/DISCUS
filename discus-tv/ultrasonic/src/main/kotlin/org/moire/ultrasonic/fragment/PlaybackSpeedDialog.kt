/*
 * PlaybackSpeedDialog.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.Context
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import java.text.NumberFormat
import org.moire.ultrasonic.R

/** How fast the music plays; its pitch stays the same. Until the player is closed. */
object PlaybackSpeedDialog {
    private val speeds = listOf(0.5f, 0.75f, 0.9f, 1f, 1.1f, 1.25f, 1.5f, 1.75f, 2f)

    fun show(context: Context, current: Float, onPick: (Float) -> Unit) {
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.speed_title)
            .setSingleChoiceItems(
                speeds.map { label(context, it) }.toTypedArray(),
                speeds.indexOf(current)
            ) { dialog, which ->
                onPick(speeds[which])
                dialog.dismiss()
            }
            .setNegativeButton(R.string.common_cancel, null)
            .show()
    }

    fun label(context: Context, speed: Float): String = if (speed == 1f) {
        context.getString(R.string.speed_normal)
    } else {
        context.getString(R.string.speed_times, NumberFormat.getInstance().format(speed))
    }
}
