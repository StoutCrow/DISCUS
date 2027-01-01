/*
 * SmartLists.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.util.Calendar
import kotlin.random.Random
import org.json.JSONObject
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PlayCount
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track

private const val SMART_LIST_PREFIX = "disctop-smart:"

/** True for the id of a playlist whose rules were made in Disctop (read-only here). */
fun isSmartListId(id: String?): Boolean = id != null && id.startsWith(SMART_LIST_PREFIX)

enum class SmartOrder { SHUFFLED, MOST_PLAYED, LONGEST_UNPLAYED, HIGHEST_RATED, ARTIST }

/** The rules of a smart playlist, as in Disctop's SmartPlaylists.cs. Zero or empty is off. */
data class SmartList(
    val id: String,
    val name: String,
    val minRating: Int = 0,
    val starredOnly: Boolean = false,
    val notPlayedMonths: Int = 0,
    val playedWithinMonths: Int = 0,
    val minPlays: Int = 0,
    /** Null is off; 0 means never played. */
    val maxPlays: Int? = null,
    val genre: String = "",
    val artist: String = "",
    val yearFrom: Int = 0,
    val yearTo: Int = 0,
    val order: SmartOrder = SmartOrder.SHUFFLED,
    val limit: Int = 0
) {
    private class Song(val track: Track, val plays: Int, val last: Long)

    /** The songs that meet the rules, in order. [heard] are the plays of all devices by [trackKey]. */
    fun fill(
        songs: List<Track>,
        heard: Map<String, PlayCount>,
        now: Long,
        rng: Random
    ): List<Track> {
        val found = songs.distinctBy(::trackKey).map { read(it, heard) }.filter { meets(it, now) }
        val ordered = when (order) {
            SmartOrder.SHUFFLED -> found.shuffled(rng)

            SmartOrder.MOST_PLAYED ->
                found.sortedWith(
                    compareByDescending<Song> {
                        it.plays
                    }.thenByDescending { it.last }
                )

            SmartOrder.LONGEST_UNPLAYED -> found.sortedBy { it.last }

            SmartOrder.HIGHEST_RATED -> found.sortedWith(
                compareByDescending<Song> { it.track.userRating ?: 0 }.thenByDescending { it.plays }
            )

            SmartOrder.ARTIST -> found.sortedWith(
                compareBy(
                    { sortKey(it.track.artist) },
                    { sortKey(it.track.album) },
                    { sortKey(it.track.title) }
                )
            )
        }
        return (if (limit > 0) ordered.take(limit) else ordered).map { it.track }
    }

    /** The larger count, not the sum: plays of the server's songs are known here and there. */
    private fun read(track: Track, heard: Map<String, PlayCount>): Song {
        val here = heard[trackKey(track)]
        val last = maxOf(track.lastPlayed?.time ?: 0, here?.lastAt ?: 0)
        val plays = maxOf(track.playCount ?: 0, here?.plays ?: 0, if (last > 0) 1 else 0)
        return Song(track, plays, last)
    }

    private fun meets(song: Song, now: Long): Boolean {
        val track = song.track
        return (track.userRating ?: 0) >= minRating && (!starredOnly || track.starred) &&
            meetsPlays(song, now) &&
            has(track.genre, genre) && has(track.artist, artist) && meetsYear(track.year ?: 0)
    }

    private fun meetsPlays(song: Song, now: Long) =
        (notPlayedMonths <= 0 || song.last < monthsBefore(now, notPlayedMonths)) &&
            (playedWithinMonths <= 0 || song.last >= monthsBefore(now, playedWithinMonths)) &&
            song.plays >= minPlays && (maxPlays == null || song.plays <= maxPlays)

    private fun meetsYear(year: Int) =
        (yearFrom <= 0 || year >= yearFrom) && (yearTo <= 0 || year in 1..yearTo)

    private fun has(value: String?, wanted: String) =
        wanted.isBlank() || value.orEmpty().contains(wanted.trim(), ignoreCase = true)

    private fun monthsBefore(now: Long, months: Int) = Calendar.getInstance().run {
        timeInMillis = now
        add(Calendar.MONTH, -months)
        timeInMillis
    }

    companion object {
        /** An order this version doesn't know is shuffled. */
        fun of(json: JSONObject): SmartList? {
            val id = json.optString("id")
            val name = json.optString("name")
            if (id.isEmpty() || name.isEmpty()) return null
            val order = json.optString("order")
            return SmartList(
                id = id,
                name = name,
                minRating = json.optInt("minRating"),
                starredOnly = json.optBoolean("starredOnly"),
                notPlayedMonths = json.optInt("notPlayedMonths"),
                playedWithinMonths = json.optInt("playedWithinMonths"),
                minPlays = json.optInt("minPlays"),
                maxPlays = if (json.isNull("maxPlays")) null else json.optInt("maxPlays"),
                genre = json.optString("genre"),
                artist = json.optString("artist"),
                yearFrom = json.optInt("yearFrom"),
                yearTo = json.optInt("yearTo"),
                order = SmartOrder.entries.find {
                    it.name.replace("_", "").equals(order, ignoreCase = true)
                } ?: SmartOrder.SHUFFLED,
                limit = json.optInt("limit")
            )
        }
    }
}

/** Disctop's smart playlists, filled with the songs of this phone and its server. */
class SmartLists(
    private val allSongs: AllSongs,
    private val dao: OverlayDao,
    private val shared: SharedHistory,
    private val disctop: FromDisctop
) {
    /** Blocks; call it off the main thread. */
    fun list(): List<Playlist> {
        disctop.read()
        if (disctop.lists.isNotEmpty()) shared.refresh() // the PC's plays count when one is opened
        return disctop.lists.sortedBy { it.name.lowercase() }
            .map { Playlist(id = SMART_LIST_PREFIX + it.id, name = it.name, comment = "Disctop") }
    }

    /** Blocks like [list]. */
    fun tracks(id: String): List<Track> {
        if (disctop.lists.isEmpty()) disctop.read()
        val list = disctop.lists.find { SMART_LIST_PREFIX + it.id == id } ?: return emptyList()
        return list.fill(allSongs.load(), heard(), System.currentTimeMillis(), Random.Default)
    }

    private fun heard(): Map<String, PlayCount> {
        val others = shared.state.value.plays.groupBy { it.trackKey }
            .map { (key, plays) -> PlayCount(key, plays.size, plays.maxOf { it.startedAt }) }
        return (dao.playCounts(0) + others).groupBy { it.trackKey }.mapValues { (key, counts) ->
            PlayCount(key, counts.sumOf { it.plays }, counts.maxOf { it.lastAt })
        }
    }
}
