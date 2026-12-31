/*
 * TvSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.core.content.edit
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.BuildConfig
import org.moire.ultrasonic.R
import org.moire.ultrasonic.lyrics.OnlineLyricsSettings
import org.moire.ultrasonic.service.KeepPlaying
import org.moire.ultrasonic.tv.visual.Visual
import org.moire.ultrasonic.tv.visual.canVisualize
import org.moire.ultrasonic.util.Settings

/**
 * What a television needs set once. Saved under the phone's names, so the player and the
 * downloads read them as they always do.
 */
class TvSettings(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_settings)
    override val place = TvPlace.SETTINGS
    private val rows: ViewGroup = view.findViewById(R.id.tv_rows)

    override fun start() {
        buildRows(focusAt = 0)
    }

    private fun buildRows(focusAt: Int) {
        rows.removeAllViews()
        row(R.string.tv_server, { host.activeServer.getActiveServer().name }) {
            host.push(TvSignIn(host, first = false))
        }
        playerStyleRows()
        choice(
            R.string.tv_stream_quality,
            R.string.setting_key_max_bitrate_wifi,
            R.array.maxBitrateNames,
            R.array.maxBitrateValues,
            "320"
        )
        choice(
            R.string.tv_download_quality,
            R.string.setting_key_max_bitrate_pinning,
            R.array.maxBitrateNames,
            R.array.maxBitrateValues,
            "320"
        )
        choice(
            R.string.settings_cache_size,
            R.string.setting_key_cache_size,
            R.array.cacheSizeNames,
            R.array.cacheSizeValues,
            "5000"
        )
        choice(
            R.string.settings_replaygain_title,
            R.string.setting_key_replaygain,
            R.array.replayGainNames,
            R.array.replayGainValues,
            text(R.string.setting_key_replaygain_disabled)
        )
        crossfade()
        toggle(R.string.settings_keep_playing_title, { KeepPlaying.on }) { KeepPlaying.on = it }
        toggle(
            R.string.settings_lyrics_online_title,
            { OnlineLyricsSettings.mode == OnlineLyricsSettings.ON }
        ) {
            OnlineLyricsSettings.mode =
                if (it) OnlineLyricsSettings.ON else OnlineLyricsSettings.OFF
        }
        row(R.string.tv_pair, { host.paired.all.value.joinToString { it.name } }) {
            host.push(TvPair(host))
        }
        row(R.string.tv_origins_credits, { text(R.string.tv_origins_credits_value) }) {
            showOriginsDialog()
        }
        row(R.string.tv_version, { BuildConfig.VERSION_NAME }) {}
        val target = rows.getChildAt(focusAt.coerceIn(0, (rows.childCount - 1).coerceAtLeast(0)))
        target?.let(::focusOn)
    }

    private fun playerStyleRows() {
        val modeIndex = rows.childCount
        val modes = TvUiMode.entries
        val modeNames = Array(modes.size) { text(modes[it].label) }
        row(R.string.tv_player_mode, { text(TvStyleSettings.mode.label) }) {
            pick(R.string.tv_player_mode, modeNames, modes.indexOf(TvStyleSettings.mode)) { which ->
                val chosen = modes[which]
                if (chosen != TvStyleSettings.mode) {
                    TvStyleSettings.mode = chosen
                    buildRows(focusAt = modeIndex)
                }
            }
        }
        toggle(R.string.tv_artist_intent, { TvStyleSettings.artistIntent }) {
            TvStyleSettings.artistIntent = it
        }
        if (!TvStyleSettings.isComplex) return
        if (canVisualize(host)) {
            val visuals = Visual.entries
            val visualNames = Array(visuals.size) { text(visuals[it].title) }
            row(R.string.tv_visual_mode, { text(TvStyleSettings.visual.title) }) { refresh ->
                pick(
                    R.string.tv_visual_mode,
                    visualNames,
                    visuals.indexOf(TvStyleSettings.visual)
                ) { which ->
                    TvStyleSettings.visual = visuals[which]
                    refresh()
                }
            }
            val reactivities = VisualReactivity.entries
            val reactNames = Array(reactivities.size) { text(reactivities[it].label) }
            row(R.string.tv_visual_reactivity, { text(TvStyleSettings.reactivity.label) }) { refresh ->
                pick(
                    R.string.tv_visual_reactivity,
                    reactNames,
                    reactivities.indexOf(TvStyleSettings.reactivity)
                ) { which ->
                    TvStyleSettings.reactivity = reactivities[which]
                    refresh()
                }
            }
        }
        toggle(R.string.tv_album_accent, { TvStyleSettings.albumAccent }) {
            TvStyleSettings.albumAccent = it
        }
        val accents = TvAccentTheme.entries
        val accentNames = Array(accents.size) { text(accents[it].label) }
        row(R.string.tv_accent_theme, { text(TvStyleSettings.accentTheme.label) }) { refresh ->
            pick(
                R.string.tv_accent_theme,
                accentNames,
                accents.indexOf(TvStyleSettings.accentTheme)
            ) { which ->
                TvStyleSettings.accentTheme = accents[which]
                refresh()
            }
        }
        toggle(R.string.tv_era_analog, { TvStyleSettings.eraAnalog }) {
            TvStyleSettings.eraAnalog = it
        }
        val decks = TvDeckStyle.entries
        val deckNames = Array(decks.size) { text(decks[it].label) }
        row(R.string.tv_deck_style, { text(TvStyleSettings.deckStyle.label) }) { refresh ->
            pick(
                R.string.tv_deck_style,
                deckNames,
                decks.indexOf(TvStyleSettings.deckStyle)
            ) { which ->
                TvStyleSettings.deckStyle = decks[which]
                refresh()
            }
        }
    }

    private fun row(label: Int, value: () -> String, act: (refresh: () -> Unit) -> Unit) {
        val row: View = host.layoutInflater.inflate(R.layout.tv_setting, rows, false)
        row.findViewById<TextView>(R.id.tv_setting_name).setText(label)
        val shown = row.findViewById<TextView>(R.id.tv_setting_value)
        shown.text = value()
        row.setOnClickListener { act { shown.text = value() } }
        rows.addView(row)
    }

    private fun toggle(label: Int, on: () -> Boolean, set: (Boolean) -> Unit) =
        row(label, { text(if (on()) R.string.tv_on else R.string.tv_off) }) { refresh ->
            set(!on())
            refresh()
        }

    private fun showOriginsDialog() {
        MaterialAlertDialogBuilder(host)
            .setTitle(R.string.tv_origins_credits)
            .setMessage(R.string.tv_origins_credits_body)
            .setPositiveButton(android.R.string.ok, null)
            .show()
    }

    private fun pick(label: Int, names: Array<String>, at: Int, picked: (Int) -> Unit) {
        MaterialAlertDialogBuilder(host)
            .setTitle(label)
            .setSingleChoiceItems(names, at) { dialog, which ->
                picked(which)
                dialog.dismiss()
            }
            .show()
    }

    private fun choice(label: Int, key: Int, names: Int, values: Int, fallback: String) {
        val shown = host.resources.getStringArray(names)
        val saved = host.resources.getStringArray(values)
        fun at() = saved.indexOf(Settings.preferences.getString(text(key), fallback))
        row(label, { shown.getOrElse(at()) { "" } }) { refresh ->
            pick(label, shown, at()) { which ->
                Settings.preferences.edit { putString(text(key), saved[which]) }
                refresh()
            }
        }
    }

    private fun crossfade() {
        val label = R.string.settings_crossfade_title
        val names = Array(MOST_FADE + 1) { if (it == 0) text(R.string.tv_off) else "$it" }
        row(label, { names[Settings.crossfadeSeconds.coerceIn(0, MOST_FADE)] }) { refresh ->
            pick(label, names, Settings.crossfadeSeconds) { which ->
                Settings.crossfadeSeconds = which
                refresh()
            }
        }
    }

    private companion object {
        const val MOST_FADE = 12
    }
}
