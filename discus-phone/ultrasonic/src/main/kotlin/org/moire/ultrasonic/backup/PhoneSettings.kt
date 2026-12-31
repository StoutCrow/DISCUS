/*
 * PhoneSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.backup

import android.content.SharedPreferences
import androidx.core.content.edit
import org.json.JSONArray
import org.json.JSONObject
import org.moire.ultrasonic.audiofx.EqualizerSound
import org.moire.ultrasonic.lyrics.LyricsDelay

/**
 * The settings that go into a backup: only those named here. Never add one that holds an address,
 * the name of a network, a key or a folder, or that lets the app ask somebody on the internet.
 */
class PhoneSettings(val widgets: WidgetCopies, private val prefs: () -> SharedPreferences) {
    fun saveWidgets() = JSONObject(widgets.now().mapValues { JSONArray(it.value) })

    /** For each kind of widget that is not as [saved], what to set. */
    fun widgetChanges(saved: JSONObject): List<Change.SetWidgets> {
        val here = widgets.now()
        return saved.keys().asSequence().mapNotNull { kind ->
            val wanted = widgets.checked(kind, saved.strings(kind)) ?: return@mapNotNull null
            val now = here[kind].orEmpty()
            val isSame = now.zip(wanted).all { it.first == it.second }
            val missing = wanted.size > now.size
            Change.SetWidgets(kind, wanted, missing)
                .takeUnless { isSame && (!missing || widgets.waiting(kind) == wanted) }
        }.toList()
    }

    fun save(): JSONObject {
        val all = prefs().all
        return JSONObject().apply {
            all.keys.filter { isOk(it, all[it]) }.forEach { put(it, all[it]) }
        }
    }

    /** What of [saved] makes sense and is not so here. */
    fun changes(saved: JSONObject): Map<String, Any> {
        val here = prefs().all
        return saved.keys().asSequence().associateWith { saved.get(it) }
            .filter { (key, value) -> isOk(key, value) && here[key] != value }
    }

    fun now(key: String): Any? = prefs().all[key]

    /** A null [value] makes it what it is in a new app. */
    fun set(key: String, value: Any?) {
        if (value != null && !isOk(key, value)) return
        prefs().edit {
            when (value) {
                null -> remove(key)
                is Boolean -> putBoolean(key, value)
                is Int -> putInt(key, value)
                else -> putString(key, value.toString())
            }
        }
    }

    /** A value of another kind would stop the app at the place where it is read. */
    private fun isOk(key: String, value: Any?): Boolean = when (value) {
        is Boolean -> key in SWITCHES
        is Int -> key in NUMBERS || key.startsWith(LyricsDelay.PREFIX)
        is String -> isText(key, value)
        else -> false
    }

    private fun isText(key: String, value: String) = when {
        key in WHOLE -> value.toIntOrNull() != null
        key.startsWith(SOUND) -> EqualizerSound.decode(value) != null
        else -> key in TEXTS
    }

    private companion object {
        /** The equalizer of each speaker. */
        const val SOUND = "sound_for_"

        val TEXTS = setOf(
            "theme", "uiMode", "replayGain", "overrideLanguage", "lastAlbumSortOrder",
            "lastSongsSortOrder", "accent_colour", "visualizer_style", "power_profile",
            "rich_motion", "library_row_order", "library_rows_hidden", "car_look", "car_cable",
            "swipe_song_right", "swipe_song_left", "lock_left", "lock_right", "lock_view",
            "quick_mix"
        )

        /** Whole numbers that are kept as text. */
        val WHOLE = setOf(
            "maxBitrateWifi", "maxBitrateMobile", "maxBitratePinning", "cacheSize", "preloadCount",
            "maxAlbums", "maxSongs", "maxArtists", "defaultAlbums", "defaultSongs",
            "defaultArtists", "incrementTime", "album_grid_columns", "stage_after", "quick_sleep",
            "smartDownloadsLimit"
        )

        val NUMBERS = setOf(
            "crossfadeSeconds",
            "parallelDownloads",
            "resumeOnBluetoothDevice",
            "pauseOnBluetoothDevice",
            "library_artist_look",
            "library_album_look"
        )

        val SWITCHES = setOf(
            "wifiRequiredForDownload", "scanSdCard", "keepScreenOn", "useFolderForAlbumArtist",
            "showTrackNumber", "playback.resume_play_on_headphones_plug", "showNowPlaying",
            "transitionToDownloadOnPlay", "showNowPlayingDetails", "scrobble", "useId3Tags",
            "showArtistPicture", "discAndTrackSort", "clearBookmark", "saveBookmarkOnPause",
            "use_hw_offload", "showConfirmationDialog", "colours_match_phone", "cover_colours",
            "lyrics_word_sweep", "visualizer", "song_covers", "power_auto", "stage_analog",
            "car_clock", "stage_details", "stage_lyrics", "stage_quality", "stage_up_next",
            "stage_awake", "swipe_mini_player", "swipe_cover", "swipe_tabs", "phone_first",
            "keep_playing", "smartDownloads", "lock_player", "truckList"
        )
    }
}
