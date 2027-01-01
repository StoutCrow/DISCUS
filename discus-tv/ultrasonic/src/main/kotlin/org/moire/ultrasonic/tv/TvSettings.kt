/*
 * TvSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.content.Intent
import android.view.ViewGroup
import androidx.core.content.edit
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.BuildConfig
import org.moire.ultrasonic.R
import org.moire.ultrasonic.audiofx.SoundOutput
import org.moire.ultrasonic.fragment.SleepTimerDialog
import org.moire.ultrasonic.lyrics.LyricsDelay
import org.moire.ultrasonic.lyrics.OnlineLyricsSettings
import org.moire.ultrasonic.service.KeepPlaying
import org.moire.ultrasonic.service.SleepTimer
import org.moire.ultrasonic.tv.visual.Visual
import org.moire.ultrasonic.tv.visual.canVisualize
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.view.analog.DeckFinish
import org.moire.ultrasonic.view.analog.RecordColour

/**
 * What a television can be set to, in the order of the other Discus apps. Saved under the phone's
 * names where the phone has them, so the player and the downloads read them as they always do.
 */
class TvSettings(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_settings)
    override val place = TvPlace.SETTINGS
    private val rows = TvRows(this, view.findViewById<ViewGroup>(R.id.tv_rows))

    override fun start() = build(focusAt = 0)

    private fun build(focusAt: Int) {
        rows.clear()
        rows.row(R.string.tv_server, { host.activeServer.getActiveServer().name }) {
            host.push(TvSignIn(host, first = false))
        }
        look()
        lyrics()
        fullScreen()
        sound()
        thisTv()
        rows.focus(focusAt)
    }

    private fun look() {
        rows.heading(R.string.tv_look)
        val at = rows.count
        rows.choose(
            R.string.tv_player_mode,
            TvUiMode.entries,
            { text(it.label) },
            { TvStyleSettings.mode }
        ) {
            if (it != TvStyleSettings.mode) {
                TvStyleSettings.mode = it
                build(focusAt = at)
            }
        }
        rows.choose(
            R.string.tv_theme,
            listOf(false, true),
            { text(if (it) R.string.tv_theme_light else R.string.tv_theme_dark) },
            { TvStyleSettings.lightTheme }
        ) {
            if (it != TvStyleSettings.lightTheme) {
                TvStyleSettings.lightTheme = it
                host.redraw()
            }
        }
        rows.choose(
            R.string.tv_accent_theme,
            TvAccentTheme.entries,
            { text(it.label) },
            { TvStyleSettings.accentTheme }
        ) {
            if (it != TvStyleSettings.accentTheme) {
                TvStyleSettings.accentTheme = it
                host.redraw()
            }
        }
        rows.toggle(R.string.tv_artist_intent, { TvStyleSettings.artistIntent }) {
            TvStyleSettings.artistIntent = it
        }
        if (!TvStyleSettings.isComplex) return
        rows.toggle(R.string.tv_album_accent, { TvStyleSettings.albumAccent }) {
            TvStyleSettings.albumAccent = it
        }
        rows.choose(
            R.string.tv_deck_style,
            TvDeckStyle.entries,
            { text(it.label) },
            { TvStyleSettings.deckStyle }
        ) { TvStyleSettings.deckStyle = it }
        rows.toggle(R.string.tv_era_analog, { TvStyleSettings.eraAnalog }) {
            TvStyleSettings.eraAnalog = it
        }
        rows.choose(
            R.string.deck_finish,
            DeckFinish.entries,
            { text(it.label) },
            { StageSettings.finish }
        ) { StageSettings.finish = it }
        rows.choose(
            R.string.deck_record,
            RecordColour.entries,
            { text(it.label) },
            { StageSettings.record }
        ) { StageSettings.record = it }
        if (canVisualize(host)) visualizer()
        rows.toggle(R.string.tv_reduce_effects, { TvStyleSettings.reduceEffects }) {
            TvStyleSettings.reduceEffects = it
        }
    }

    private fun visualizer() {
        rows.choose(
            R.string.tv_visual_mode,
            Visual.entries,
            { text(it.title) },
            { TvStyleSettings.visual }
        ) { TvStyleSettings.visual = it }
        rows.choose(
            R.string.tv_visual_reactivity,
            VisualReactivity.entries,
            { text(it.label) },
            { TvStyleSettings.reactivity }
        ) { TvStyleSettings.reactivity = it }
        rows.toggle(R.string.tv_visual_auto, { TvStyleSettings.autoVisual }) {
            TvStyleSettings.autoVisual = it
        }
    }

    private fun lyrics() {
        rows.heading(R.string.tv_lyrics)
        rows.choose(
            R.string.tv_lyric_size,
            TvStyleSettings.LYRIC_SIZES,
            { "$it%" },
            { TvStyleSettings.lyricSize }
        ) { TvStyleSettings.lyricSize = it }
        rows.choose(
            R.string.tv_lyric_font,
            TvLyricFont.entries,
            { text(it.label) },
            { TvStyleSettings.lyricFont }
        ) { TvStyleSettings.lyricFont = it }
        rows.choose(
            R.string.tv_lyric_side,
            listOf(false, true),
            { text(if (it) R.string.tv_side_center else R.string.tv_side_left) },
            { TvStyleSettings.lyricCentered }
        ) { TvStyleSettings.lyricCentered = it }
        rows.choose(
            R.string.tv_lyric_lines,
            TvStyleSettings.LYRIC_LINES,
            { if (it == 0) text(R.string.tv_filter_all) else "$it" },
            { TvStyleSettings.lyricLines }
        ) { TvStyleSettings.lyricLines = it }
        rows.row(
            R.string.lyrics_delay_title,
            { LyricsDelay.text(host, LyricsDelay.of(SoundOutput.current(host))) }
        ) { refresh -> lyricsTiming(refresh) }
        rows.toggle(
            R.string.settings_lyrics_online_title,
            { OnlineLyricsSettings.mode == OnlineLyricsSettings.ON }
        ) {
            OnlineLyricsSettings.mode =
                if (it) OnlineLyricsSettings.ON else OnlineLyricsSettings.OFF
        }
    }

    private fun fullScreen() {
        rows.heading(R.string.stage_full)
        val names = host.resources.getStringArray(R.array.stageAfterNames)
        val seconds = host.resources.getStringArray(R.array.stageAfterValues).map { it.toInt() }
        rows.choose(
            R.string.stage_after,
            seconds,
            { names[seconds.indexOf(it)] },
            { TvStyleSettings.fullAfterSeconds.takeIf { it in seconds } ?: 0 }
        ) { TvStyleSettings.fullAfterSeconds = it }
        rows.toggle(R.string.stage_clock, { StageSettings.clock }) { StageSettings.clock = it }
        rows.toggle(R.string.stage_details, { StageSettings.details }) {
            StageSettings.details = it
        }
        rows.toggle(R.string.stage_lyrics, { StageSettings.lyrics }) { StageSettings.lyrics = it }
        rows.toggle(R.string.stage_quality, { StageSettings.quality }) {
            StageSettings.quality = it
        }
        rows.toggle(R.string.stage_next, { StageSettings.upNext }) { StageSettings.upNext = it }
    }

    private fun sound() {
        rows.heading(R.string.tv_sound)
        rows.row(R.string.equalizer_label, { "" }) { host.push(TvEqualizer(host)) }
        rows.row(
            R.string.sleep_title,
            { SleepTimerDialog.label(host, SleepTimer.shared.state.value) ?: text(R.string.tv_off) }
        ) { SleepTimerDialog.show(host) }
        saved(
            R.string.settings_replaygain_title,
            R.string.setting_key_replaygain,
            R.array.replayGainNames,
            R.array.replayGainValues,
            text(R.string.setting_key_replaygain_disabled)
        )
        rows.choose(
            R.string.settings_crossfade_title,
            (0..MOST_FADE).toList(),
            { if (it == 0) text(R.string.tv_off) else "$it" },
            { Settings.crossfadeSeconds.coerceIn(0, MOST_FADE) }
        ) { Settings.crossfadeSeconds = it }
        rows.toggle(R.string.settings_keep_playing_title, { KeepPlaying.on }) {
            KeepPlaying.on = it
        }
        saved(
            R.string.tv_stream_quality,
            R.string.setting_key_max_bitrate_wifi,
            R.array.maxBitrateNames,
            R.array.maxBitrateValues,
            "320"
        )
        saved(
            R.string.tv_download_quality,
            R.string.setting_key_max_bitrate_pinning,
            R.array.maxBitrateNames,
            R.array.maxBitrateValues,
            "320"
        )
    }

    private fun thisTv() {
        rows.heading(R.string.tv_this_tv)
        saved(
            R.string.settings_cache_size,
            R.string.setting_key_cache_size,
            R.array.cacheSizeNames,
            R.array.cacheSizeValues,
            "5000"
        )
        rows.row(R.string.tv_pair, { host.paired.all.value.joinToString { it.name } }) {
            host.push(TvPair(host))
        }
        rows.row(R.string.tour_title, { text(R.string.tour_summary) }) { host.replayTour() }
        rows.row(R.string.tv_origins_credits, { text(R.string.tv_origins_credits_value) }) {
            MaterialAlertDialogBuilder(host)
                .setTitle(R.string.tv_origins_credits)
                .setMessage(R.string.tv_origins_credits_body)
                .setPositiveButton(android.R.string.ok, null)
                .show()
        }
        val dreams = Intent(android.provider.Settings.ACTION_DREAM_SETTINGS)
        if (dreams.resolveActivity(host.packageManager) != null) {
            rows.row(R.string.tv_screen_saver, { "" }) { host.startActivity(dreams) }
        }
        rows.row(R.string.tv_version, { BuildConfig.VERSION_NAME }) {}
    }

    /** A list the phone has too, kept as text under its key. */
    private fun saved(label: Int, key: Int, names: Int, values: Int, fallback: String) {
        val shown = host.resources.getStringArray(names)
        val saved = host.resources.getStringArray(values)
        fun at() = saved.indexOf(Settings.preferences.getString(text(key), fallback))
        rows.row(label, { shown.getOrElse(at()) { "" } }) { refresh ->
            rows.pick(label, shown, at()) { which ->
                Settings.preferences.edit { putString(text(key), saved[which]) }
                refresh()
            }
        }
    }

    private companion object {
        const val MOST_FADE = 12
    }
}
