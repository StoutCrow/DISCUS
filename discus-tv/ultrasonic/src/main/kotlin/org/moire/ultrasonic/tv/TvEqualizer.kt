/*
 * TvEqualizer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.ViewGroup
import android.widget.TextView
import androidx.lifecycle.asFlow
import java.util.Locale
import kotlin.math.abs
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.audiofx.EqualizerController
import timber.log.Timber

private const val STEP_MB = 150
private const val MB_PER_DB = 100f
private const val MILLI = 1000

/** The sound, band by band. It belongs to the player, so there is none before it has played. */
class TvEqualizer(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_settings)
    private val rows = TvRows(this, view.findViewById<ViewGroup>(R.id.tv_rows))

    override fun start() {
        view.findViewById<TextView>(R.id.tv_title).setText(R.string.equalizer_label)
        scope.launch { EqualizerController.get().asFlow().collect { build() } }
        if (EqualizerController.get().value == null) build()
    }

    override fun onHide() {
        EqualizerController.get().value?.saveSettings()
    }

    @Suppress("TooGenericExceptionCaught") // some devices throw anything here
    private fun build() {
        rows.clear()
        val sound = EqualizerController.get().value?.equalizer
        if (sound == null) {
            rows.row(R.string.tv_eq_none, { "" }) {}
            return rows.focus(0)
        }
        try {
            rows.toggle(R.string.equalizer_enabled, { sound.enabled }) { sound.enabled = it }
            val presets = (0 until sound.numberOfPresets).map { sound.getPresetName(it.toShort()) }
            fun preset() = runCatching { sound.currentPreset.toInt() }.getOrDefault(-1)
            rows.row(
                R.string.equalizer_preset,
                { presets.getOrNull(preset()) ?: text(R.string.tv_eq_custom) }
            ) {
                rows.pick(R.string.equalizer_preset, presets.toTypedArray(), preset()) {
                    sound.usePreset(it.toShort())
                    build()
                }
            }
            val (least, most) = sound.bandLevelRange.let { it[0].toInt() to it[1].toInt() }
            val levels = (least..most step STEP_MB).toList().let {
                if (0 in
                    it
                ) {
                    it
                } else {
                    (it + 0).sorted()
                }
            }
            val names = levels.map(::level).toTypedArray()
            for (band in 0 until sound.numberOfBands) {
                val label = host.getString(
                    R.string.tv_eq_band,
                    hertz(sound.getCenterFreq(band.toShort()) / MILLI)
                )
                rows.row(label, { level(sound.getBandLevel(band.toShort()).toInt()) }) { refresh ->
                    val now = sound.getBandLevel(band.toShort()).toInt()
                    rows.pick(label, names, levels.indices.minBy { abs(levels[it] - now) }) {
                        sound.setBandLevel(band.toShort(), levels[it].toShort())
                        refresh()
                    }
                }
            }
        } catch (broken: Exception) {
            Timber.w(broken, "The equalizer can't be read")
        }
        rows.focus(0)
    }

    private fun level(mb: Int) = host.getString(
        R.string.tv_eq_level,
        String.format(
            Locale.getDefault(),
            "%+.1f",
            mb / MB_PER_DB
        )
    )

    private fun hertz(hz: Int) = String.format(Locale.getDefault(), "%,d", hz)
}
