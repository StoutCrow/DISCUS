/*
 * CarOffer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.media.AudioManager
import android.view.View
import androidx.activity.ComponentActivity
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.google.android.material.snackbar.Snackbar
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.aboveBottomBar
import org.moire.ultrasonic.util.CarCable
import org.moire.ultrasonic.util.CarSettings

/** Car mode when a cable goes into the headphone jack while Discus is on the screen. */
class CarOffer(private val activity: ComponentActivity, private val open: () -> Unit) {
    fun start(root: View) = activity.lifecycleScope.launch {
        activity.repeatOnLifecycle(Lifecycle.State.STARTED) {
            val plugs = object : BroadcastReceiver() {
                override fun onReceive(context: Context, intent: Intent) {
                    // The first one only tells how things are already.
                    if (isInitialStickyBroadcast) return
                    if (intent.getIntExtra("state", 0) == 1) onPlugged(root)
                }
            }
            ContextCompat.registerReceiver(
                activity,
                plugs,
                IntentFilter(AudioManager.ACTION_HEADSET_PLUG),
                ContextCompat.RECEIVER_NOT_EXPORTED
            )
            try {
                awaitCancellation()
            } finally {
                activity.unregisterReceiver(plugs)
            }
        }
    }

    private fun onPlugged(root: View) = when (CarSettings.cable) {
        CarCable.OPEN -> open()

        CarCable.OFFER -> Snackbar.make(root, R.string.car_offer, SHOW_MS)
            .setAction(R.string.car_title) { open() }
            .aboveBottomBar(activity)
            .show()

        CarCable.NOTHING -> Unit
    }

    private companion object {
        const val SHOW_MS = 8_000
    }
}
