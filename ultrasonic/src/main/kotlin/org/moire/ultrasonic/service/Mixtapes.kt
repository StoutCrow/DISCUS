/*
 * Mixtapes.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import java.io.File
import java.io.IOException
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.StringSetting
import org.moire.ultrasonic.view.tapeCard
import timber.log.Timber

private const val TAPE_PREFIX = "disctop-tape:"
private const val LIST_PREFIX = "disctop-list:"

/** True for a mixtape or a playlist that was put together in Disctop. */
fun isMadeListId(id: String?): Boolean =
    id != null && (id.startsWith(TAPE_PREFIX) || id.startsWith(LIST_PREFIX))

/** Songs chosen one by one in Disctop: a playlist, or the two sides of a [Tape]. */
data class MadeList(
    val id: String,
    val name: String,
    val changedAt: Long,
    val sideA: List<NamedSong>,
    val sideB: List<NamedSong> = emptyList(),
    val tape: Tape? = null
) {
    /** [minutes] is the whole tape, half of it on each side; [colour] is that of its shell. */
    data class Tape(val note: String, val minutes: Int, val colour: Int?, val cover: String?)

    val listId get() = (if (tape == null) LIST_PREFIX else TAPE_PREFIX) + id
}

/** A [list] with the songs of it that are here, and how many are not. */
class FoundList(
    val list: MadeList,
    val sideA: List<Track>,
    val sideB: List<Track>,
    val missing: Int
) {
    val songs get() = sideA + sideB
}

/** The mixtapes and playlists that Disctop made, with the songs of this phone and its server. */
class MadeLists(
    private val allSongs: AllSongs,
    private val disctop: FromDisctop,
    private val pictures: () -> HistoryFolder?,
    private val cache: File
) {
    /** Blocks; call it off the main thread. Shows what [FromDisctop] read last. */
    fun list(): List<Playlist> = disctop.made
        .sortedWith(compareBy({ it.tape == null }, { it.name.lowercase() }))
        .map {
            Playlist(
                id = it.listId,
                name = it.name,
                comment = it.tape?.note?.ifEmpty { null } ?: "Disctop",
                songCount = "${it.sideA.size + it.sideB.size}"
            )
        }

    /** Blocks like [list]. */
    fun find(id: String): FoundList? {
        val list = byId(id) ?: return null
        val byTitle = allSongs.load().groupBy { sortKey(it.title) }
        fun here(song: NamedSong): Track? {
            val same = byTitle[sortKey(song.title)].orEmpty().filter(song::isSame)
            return same.find { it.id == song.trackId } ?: same.firstOrNull()
        }
        val sideA = list.sideA.mapNotNull(::here)
        val sideB = list.sideB.mapNotNull(::here)
        val missing = list.sideA.size + list.sideB.size - sideA.size - sideB.size
        return FoundList(list, sideA, sideB, missing)
    }

    private fun byId(id: String): MadeList? {
        if (disctop.made.isEmpty()) disctop.read()
        return disctop.made.find { it.listId == id }
    }

    /** The cover of a mixtape, about [width] wide; a plain card while it is not here. Blocks. */
    fun picture(id: String, width: Int): Bitmap? {
        val list = byId(id)
        val tape = list?.tape ?: return null
        return tape.cover?.let { photo(it, width) }
            ?: tapeCard(list.name, tape.colour ?: PLAIN, width)
    }

    private fun photo(name: String, width: Int): Bitmap? {
        // A changed cover gets a new name, so a copy never gets old.
        val copy = File(cache, name)
        try {
            if (!copy.exists()) {
                val bytes = pictures()?.bytes(name) ?: return null
                cache.mkdirs()
                val part = File(cache, "$name.part")
                part.writeBytes(bytes)
                part.renameTo(copy)
            }
        } catch (e: IOException) {
            Timber.i(e, "The cover of a mixtape is not here yet")
            return null
        }
        val size = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(copy.path, size)
        val options = BitmapFactory.Options().apply {
            inSampleSize = (size.outWidth / width.coerceAtLeast(1)).coerceAtLeast(1)
        }
        return BitmapFactory.decodeFile(copy.path, options)
    }

    private companion object {
        const val PLAIN = 0x5F5A52
    }
}

/** The mixtape that was put in last, as the cassette deck shows it. */
data class PlayingTape(
    val name: String,
    val minutes: Int,
    val colour: Int?,
    val songs: List<String>,
    /** The length of each of the [songs] in seconds. */
    val lengths: List<Int>,
    val onSideA: Int
) {
    fun isSideB(place: Int) = place >= onSideA

    /** How far through its side the tape is, [positionMs] into the song at [place]. */
    fun part(place: Int, positionMs: Long): Double {
        val side = if (isSideB(place)) onSideA until songs.size else 0 until onSideA
        val before = (side.first until place).sumOf { lengths[it] }
        val whole = maxOf(minutes * HALF_MINUTE, side.sumOf { lengths[it] })
        return if (whole == 0) 0.0 else (before + positionMs / SECOND) / whole
    }

    private companion object {
        const val HALF_MINUTE = 30
        const val SECOND = 1_000.0
    }
}

/** Remembers which mixtape plays, also when the app was closed meanwhile. */
object TapeDeck {
    private var saved by StringSetting("tape_playing")
    private var last: Pair<String, PlayingTape?>? = null

    fun put(found: FoundList) {
        val tape = found.list.tape ?: return
        saved = JSONObject()
            .put("name", found.list.name)
            .put("minutes", tape.minutes)
            .putOpt("colour", tape.colour)
            .put("songs", JSONArray(found.songs.map { it.id }))
            .put("lengths", JSONArray(found.songs.map { it.duration ?: 0 }))
            .put("onSideA", found.sideA.size)
            .toString()
    }

    /** The tape that a [queue] starts with; null when other music plays. */
    fun inside(queue: List<String>): PlayingTape? = tape()?.takeIf {
        it.songs.isNotEmpty() && it.songs == queue.take(it.songs.size)
    }

    /** Whether the [queue] is a tape and nothing else, which ends when it ends. */
    fun endsWith(queue: List<String>) = inside(queue)?.songs?.size == queue.size

    @Synchronized
    private fun tape(): PlayingTape? {
        val text = saved
        last?.takeIf { it.first == text }?.let { return it.second }
        val tape = if (text.isEmpty()) null else read(text)
        last = text to tape
        return tape
    }

    private fun read(text: String): PlayingTape? = try {
        val json = JSONObject(text)
        val songs = json.getJSONArray("songs")
        val lengths = json.getJSONArray("lengths")
        PlayingTape(
            json.getString("name"),
            json.getInt("minutes"),
            if (json.has("colour")) json.getInt("colour") else null,
            List(songs.length(), songs::getString),
            List(lengths.length(), lengths::getInt),
            json.getInt("onSideA")
        )
    } catch (e: JSONException) {
        Timber.w(e, "The mixtape that played is not known any more")
        null
    }
}
