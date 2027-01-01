/*
 * SoundOutput.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.audiofx

import android.content.Context
import android.media.AudioDeviceInfo
import android.media.AudioManager
import androidx.annotation.StringRes
import androidx.core.content.getSystemService
import org.moire.ultrasonic.R

/** Where the music comes out. [name] is that of the device, for those that have their own. */
data class SoundOutput(val kind: Kind, val name: String = "") {
    /** In the order Android prefers them for music. */
    enum class Kind(@StringRes val title: Int, vararg val types: Int) {
        BLUETOOTH(
            R.string.output_bluetooth,
            AudioDeviceInfo.TYPE_BLUETOOTH_A2DP,
            AudioDeviceInfo.TYPE_BLE_HEADSET,
            AudioDeviceInfo.TYPE_BLE_SPEAKER,
            AudioDeviceInfo.TYPE_HEARING_AID
        ),
        USB(
            R.string.output_usb,
            AudioDeviceInfo.TYPE_USB_HEADSET,
            AudioDeviceInfo.TYPE_USB_DEVICE
        ),
        CABLE(
            R.string.output_cable,
            AudioDeviceInfo.TYPE_WIRED_HEADSET,
            AudioDeviceInfo.TYPE_WIRED_HEADPHONES,
            AudioDeviceInfo.TYPE_LINE_ANALOG
        ),
        PHONE(R.string.output_phone)
    }

    /** What its sound is saved under. */
    val key: String get() = "$kind|$name"

    fun title(context: Context): String = name.ifEmpty { context.getString(kind.title) }

    companion object {
        fun current(context: Context): SoundOutput {
            val devices = context.getSystemService<AudioManager>()
                ?.getDevices(AudioManager.GET_DEVICES_OUTPUTS).orEmpty()
            return choose(devices.map { it.type to it.productName?.toString().orEmpty() })
        }

        /** Of [devices], as type and name, the one that music goes to. */
        internal fun choose(devices: List<Pair<Int, String>>): SoundOutput {
            Kind.entries.forEach { kind ->
                val device = devices.find { it.first in kind.types } ?: return@forEach
                // A cable has no name of its own: Android gives that of the phone.
                val name = device.second.trim().takeUnless { kind == Kind.CABLE }
                return SoundOutput(kind, name.orEmpty())
            }
            return SoundOutput(Kind.PHONE)
        }
    }
}

/** The settings of an equalizer; [preset] is -1 for levels set by hand. */
data class EqualizerSound(val enabled: Boolean, val preset: Int, val levels: List<Int>) {
    fun encode(): String = "$enabled;$preset;${levels.joinToString(",")}"

    companion object {
        /** Null when [text] is not one. */
        fun decode(text: String?): EqualizerSound? {
            val parts = text.orEmpty().split(';')
            val preset = parts.getOrNull(1)?.toIntOrNull() ?: return null
            val levels = parts.getOrNull(2).orEmpty().split(',').map { it.toIntOrNull() }
            if (null in levels) return null
            return EqualizerSound(parts[0].toBoolean(), preset, levels.filterNotNull())
        }
    }
}
