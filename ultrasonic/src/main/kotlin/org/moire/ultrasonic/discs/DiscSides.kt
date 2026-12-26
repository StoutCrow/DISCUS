/*
 * DiscSides.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.content.SharedPreferences
import androidx.core.content.edit
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.domain.Track
import timber.log.Timber

/** Where the user said that new sides of a disc start; kept on this phone. */
class DiscSides(private val preferences: () -> SharedPreferences) {
    /** The album's songs in its own order, on the sides that are known; else all on one. */
    fun songsOf(disc: Disc, tracks: List<Track>): List<DiscSong> {
        val kept = read().optJSONObject(keyOf(disc))
        // With other songs than then, the marks are in the wrong places.
        val starts = kept?.optJSONArray(STARTS)?.takeIf { kept.optInt(SONGS) == tracks.size }
        val marks = starts?.let { all -> (0 until all.length()).map(all::optInt) }.orEmpty()
        return tracks.mapIndexed { i, track -> DiscSong(track, marks.count { it <= i }) }
    }

    fun keep(disc: Disc, songs: List<DiscSong>) {
        val starts = (1 until songs.size).filter { songs[it].side != songs[it - 1].side }
        val all = read()
        if (starts.isEmpty()) {
            all.remove(keyOf(disc))
        } else {
            val mark = JSONObject().put(SONGS, songs.size).put(STARTS, JSONArray(starts))
            all.put(keyOf(disc), mark)
        }
        preferences().edit { putString(PREFERENCE, all.toString()) }
    }

    private fun keyOf(disc: Disc) = "${disc.format.word}|${disc.albumKey}"

    private fun read(): JSONObject = try {
        JSONObject(preferences().getString(PREFERENCE, null) ?: "{}")
    } catch (e: JSONException) {
        Timber.w(e, "The sides of the discs can't be read")
        JSONObject()
    }

    private companion object {
        const val PREFERENCE = "discSides"
        const val SONGS = "songs"
        const val STARTS = "starts"
    }
}
