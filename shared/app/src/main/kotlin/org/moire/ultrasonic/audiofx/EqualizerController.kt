/*
 * EqualizerController.kt
 * Copyright (C) 2009-2022 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.audiofx

import android.media.AudioDeviceCallback
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.media.audiofx.Equalizer
import android.os.Handler
import android.os.Looper
import androidx.core.content.edit
import androidx.core.content.getSystemService
import androidx.lifecycle.LiveData
import androidx.lifecycle.MutableLiveData
import java.io.Serializable
import java.lang.Exception
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.FileUtil.deserialize
import org.moire.ultrasonic.util.Settings
import timber.log.Timber

/**
 * Wrapper for [Equalizer] with automatic restoration of presets and settings, which every
 * [SoundOutput] has for itself.
 */
class EqualizerController : CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.IO) {

    @JvmField
    var equalizer: Equalizer? = null
    private var audioSessionId = 0

    /** Where the music comes out now, and so whose sound this is. */
    var output = SoundOutput.current(UApp.applicationContext())
        private set

    private val devices = object : AudioDeviceCallback() {
        override fun onAudioDevicesAdded(added: Array<out AudioDeviceInfo>?) = follow()

        override fun onAudioDevicesRemoved(removed: Array<out AudioDeviceInfo>?) = follow()
    }

    private fun audio() = UApp.applicationContext().getSystemService<AudioManager>()

    /** Another speaker: the sound of the last one is kept for when it comes back. */
    private fun follow() {
        val now = SoundOutput.current(UApp.applicationContext())
        if (now == output) return
        saveSettings()
        output = now
        // One that is new keeps the sound there is.
        saved(now.key)?.let(::apply)
        instance.value = this
    }

    fun saveSettings() {
        val sound = current() ?: return
        Settings.preferences.edit {
            putString(PREFIX + output.key, sound.encode())
            putString(PREFIX + LAST, sound.encode())
        }
    }

    fun loadSettings() {
        val sound = saved(output.key) ?: saved(LAST)
        if (sound != null) apply(sound) else loadOldSettings()
    }

    private fun saved(key: String) =
        EqualizerSound.decode(Settings.preferences.getString(PREFIX + key, null))

    @Suppress("TooGenericExceptionCaught") // some phones throw anything here
    private fun current(): EqualizerSound? {
        val now = equalizer ?: return null
        return try {
            val levels = (0 until now.numberOfBands).map { now.getBandLevel(it.toShort()).toInt() }
            val preset = runCatching { now.currentPreset.toInt() }.getOrDefault(-1)
            EqualizerSound(now.enabled, preset, levels)
        } catch (all: Exception) {
            Timber.w(all, "Failed to read the equalizer")
            null
        }
    }

    @Suppress("TooGenericExceptionCaught") // some phones throw anything here
    private fun apply(sound: EqualizerSound) {
        val now = equalizer ?: return
        try {
            sound.levels.take(now.numberOfBands.toInt()).forEachIndexed { band, level ->
                now.setBandLevel(band.toShort(), level.toShort())
            }
            if (sound.preset in 0 until now.numberOfPresets) now.usePreset(sound.preset.toShort())
            now.enabled = sound.enabled
        } catch (all: Exception) {
            Timber.w(all, "Failed to set the equalizer")
        }
    }

    /** When the player it belongs to is gone. */
    fun release() {
        audio()?.unregisterAudioDeviceCallback(devices)
        equalizer?.release()
        equalizer = null
        instance.postValue(null)
    }

    /** Before every speaker had its own, they were in one file. */
    private fun loadOldSettings() {
        if (equalizer == null) return
        launch {
            try {
                val settings = deserialize<EqualizerSettings>(
                    UApp.applicationContext(),
                    "equalizer.dat"
                )
                settings?.apply(equalizer!!)
            } catch (all: Throwable) {
                Timber.w(all, "Failed to load equalizer settings.")
            }
        }
    }

    /** Only read, from the file of older versions. */
    private class EqualizerSettings(equalizer: Equalizer) : Serializable {
        private val bandLevels: ShortArray
        private var preset: Short = 0
        private val enabled: Boolean

        fun apply(equalizer: Equalizer) {
            for (i in bandLevels.indices) {
                equalizer.setBandLevel(i.toShort(), bandLevels[i])
            }
            if (preset >= 0 && preset < equalizer.numberOfPresets) {
                equalizer.usePreset(preset)
            }
            equalizer.enabled = enabled
        }

        init {
            enabled = equalizer.enabled
            bandLevels = ShortArray(equalizer.numberOfBands.toInt())
            for (i in 0 until equalizer.numberOfBands) {
                bandLevels[i] = equalizer.getBandLevel(i.toShort())
            }
            preset = try {
                equalizer.currentPreset
            } catch (ignored: Exception) {
                -1
            }
        }

        companion object {
            private const val serialVersionUID = 6269873247206061L
        }
    }

    companion object {
        private const val PREFIX = "sound_for_"
        private const val LAST = "last"
        private val instance = MutableLiveData<EqualizerController?>()

        /**
         * Retrieves the EqualizerController as LiveData
         */
        @JvmStatic
        fun get(): LiveData<EqualizerController?> = instance

        /**
         * Initializes the EqualizerController instance with a Session
         *
         * @param sessionId
         * @return the new controller
         */
        fun create(sessionId: Int): EqualizerController? {
            val controller = EqualizerController()
            return try {
                controller.audioSessionId = sessionId
                controller.equalizer = Equalizer(0, controller.audioSessionId)
                controller.loadSettings()
                controller.audio()?.registerAudioDeviceCallback(
                    controller.devices,
                    Handler(Looper.getMainLooper())
                )
                instance.postValue(controller)
                controller
            } catch (all: Throwable) {
                Timber.w(all, "Failed to create equalizer.")
                null
            }
        }
    }
}
