/*
 * PowerMonitor.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.os.BatteryManager
import android.os.Build
import android.os.PowerManager
import androidx.core.content.ContextCompat
import androidx.core.content.getSystemService
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import org.moire.ultrasonic.app.UApp

/**
 * Feeds [PowerState] from the phone: battery (sticky broadcast), system battery saver, thermal
 * status (API 29+) and the default network. Callbacks only, no polling and no timers. Nothing
 * is registered until [state] is first read, so app start does no power work.
 */
object PowerMonitor {
    private val mutableState = MutableStateFlow(PowerState())

    val state: StateFlow<PowerState> by lazy {
        start(UApp.applicationContext())
        mutableState
    }

    private fun start(context: Context) {
        val battery = receiver { onBattery(it) }
        register(context, battery, Intent.ACTION_BATTERY_CHANGED)?.let(::onBattery)

        val power = context.getSystemService<PowerManager>() ?: return
        val saver =
            receiver { mutableState.update { it.copy(systemSaver = power.isPowerSaveMode) } }
        register(context, saver, PowerManager.ACTION_POWER_SAVE_MODE_CHANGED)
        mutableState.update { it.copy(systemSaver = power.isPowerSaveMode) }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            power.addThermalStatusListener(ContextCompat.getMainExecutor(context)) { status ->
                mutableState.update { it.copy(thermal = thermalOf(status)) }
            }
            mutableState.update { it.copy(thermal = thermalOf(power.currentThermalStatus)) }
        }

        val connectivity = context.getSystemService<ConnectivityManager>() ?: return
        // The callback fires at once with the current network, so no initial read is needed.
        // shortcut: Data Saver is re-read only when the network changes; listen to
        // ACTION_RESTRICT_BACKGROUND_CHANGED if users toggle it while on one network.
        connectivity.registerDefaultNetworkCallback(object : ConnectivityManager.NetworkCallback() {
            override fun onCapabilitiesChanged(network: Network, caps: NetworkCapabilities) {
                val metered =
                    !caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_METERED) ||
                        connectivity.restrictBackgroundStatus ==
                        ConnectivityManager.RESTRICT_BACKGROUND_STATUS_ENABLED
                mutableState.update { it.copy(metered = metered) }
            }
        })
    }

    private fun onBattery(intent: Intent) {
        val level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1)
        val scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, -1)
        if (level < 0 || scale <= 0) return
        val percent = level * 100 / scale
        val charging = intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0
        mutableState.update {
            it.copy(
                charging = charging,
                lowBattery = PowerRules.lowBattery(it.lowBattery, percent, charging),
                criticalBattery = PowerRules.criticalBattery(percent, charging)
            )
        }
    }

    internal fun thermalOf(status: Int): Thermal = when {
        status >= PowerManager.THERMAL_STATUS_SEVERE -> Thermal.SEVERE
        status >= PowerManager.THERMAL_STATUS_MODERATE -> Thermal.MODERATE
        else -> Thermal.NORMAL
    }

    private fun receiver(onIntent: (Intent) -> Unit) = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) = onIntent(intent)
    }

    // System broadcasts reach a not-exported receiver; the flag only satisfies API 33+.
    private fun register(context: Context, receiver: BroadcastReceiver, action: String): Intent? =
        ContextCompat.registerReceiver(
            context,
            receiver,
            IntentFilter(action),
            ContextCompat.RECEIVER_NOT_EXPORTED
        )
}
