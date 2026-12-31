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
import java.util.UUID
import kotlin.math.abs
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
private const val PHONE_TAPE_PREFIX = "phone-tape:"

/** True for a mixtape or a playlist that was put together in Disctop or on the phone. */
fun isMadeListId(id: String?): Boolean = id != null &&
    (
        id.startsWith(TAPE_PREFIX) || id.startsWith(LIST_PREFIX) ||
            id.startsWith(PHONE_TAPE_PREFIX)
        )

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
        if (place !in songs.indices) return 0.0
        val side = if (isSideB(place)) onSideA until songs.size else 0 until onSideA
        val safePos = positionMs.coerceAtLeast(0L)
        val before = (side.first until place).sumOf { lengths.getOrElse(it) { 0 }.coerceAtLeast(0) }
        val sideSum = side.sumOf { lengths.getOrElse(it) { 0 }.coerceAtLeast(0) }
        val whole = maxOf(minutes.coerceAtLeast(0) * HALF_MINUTE, sideSum)
        return if (whole == 0) 0.0 else ((before + safePos / SECOND) / whole).coerceIn(0.0, 1.0)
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
        if (found.songs.isEmpty()) {
            clear()
            return
        }
        saved = JSONObject()
            .put("name", found.list.name)
            .put("minutes", tape.minutes.coerceAtLeast(0))
            .putOpt("colour", tape.colour)
            .put("songs", JSONArray(found.songs.map { it.id }))
            .put("lengths", JSONArray(found.songs.map { (it.duration ?: 0).coerceAtLeast(0) }))
            .put("onSideA", found.sideA.size.coerceIn(0, found.songs.size))
            .toString()
    }

    fun clear() {
        saved = ""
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
        val minutes = json.getInt("minutes")
        val onSideA = json.getInt("onSideA")
        if (songs.length() != lengths.length() || minutes < 0 || onSideA !in 0..songs.length()) {
            Timber.w("Ignoring invalid saved mixtape state")
            null
        } else {
            PlayingTape(
                json.getString("name"),
                minutes,
                if (json.has("colour") && !json.isNull("colour")) json.getInt("colour") else null,
                List(songs.length(), songs::getString),
                List(lengths.length(), lengths::getInt),
                onSideA
            )
        }
    } catch (e: JSONException) {
        Timber.w(e, "The mixtape that played is not known any more")
        null
    }
}

/** Result of balancing tracks across Side A and Side B of a cassette tape. */
data class BalancedTape(
    val sideA: List<Track>,
    val sideB: List<Track>,
    val overflow: List<Track>,
    val sideCapacitySeconds: Int
) {
    val sideASeconds: Int get() = sideA.sumOf { (it.duration ?: 0).coerceAtLeast(0) }
    val sideBSeconds: Int get() = sideB.sumOf { (it.duration ?: 0).coerceAtLeast(0) }
    val imbalanceSeconds: Int get() = abs(sideASeconds - sideBSeconds)
    val fitsTape: Boolean get() = overflow.isEmpty()
}

/** Balances tracks between Side A and Side B respecting each side's duration capacity. */
object TapeBalancer {
    const val DEFAULT_TAPE_MINUTES = 60
    const val MIN_TAPE_MINUTES = 2
    private const val SECONDS_PER_MINUTE = 60
    private const val SIDES_COUNT = 2

    fun sideCapacitySeconds(minutes: Int): Int =
        (minutes.coerceAtLeast(MIN_TAPE_MINUTES) * SECONDS_PER_MINUTE) / SIDES_COUNT

    fun balance(
        tracks: List<Track>,
        minutes: Int = DEFAULT_TAPE_MINUTES,
        preserveOrder: Boolean = true
    ): BalancedTape {
        val sideCap = sideCapacitySeconds(minutes)
        if (tracks.isEmpty()) {
            return BalancedTape(emptyList(), emptyList(), emptyList(), sideCap)
        }
        if (preserveOrder) {
            bestContiguousSplit(tracks, sideCap)?.let { return it }
        }
        return greedyBalance(
            if (preserveOrder) tracks else tracks.sortedByDescending { durationOf(it) },
            sideCap
        )
    }

    private fun bestContiguousSplit(tracks: List<Track>, sideCap: Int): BalancedTape? {
        val durations = tracks.map(::durationOf)
        val total = durations.sum()
        if (total > sideCap * SIDES_COUNT) return null
        var prefix = 0
        var bestSplit = -1
        var bestDiff = Int.MAX_VALUE
        for (split in 0..tracks.size) {
            val suffix = total - prefix
            if (prefix <= sideCap && suffix <= sideCap) {
                val diff = abs(prefix - suffix)
                if (diff < bestDiff) {
                    bestDiff = diff
                    bestSplit = split
                }
            }
            if (split < tracks.size) prefix += durations[split]
        }
        if (bestSplit < 0) return null
        return BalancedTape(
            sideA = tracks.subList(0, bestSplit),
            sideB = tracks.subList(bestSplit, tracks.size),
            overflow = emptyList(),
            sideCapacitySeconds = sideCap
        )
    }

    private fun greedyBalance(ordered: List<Track>, sideCap: Int): BalancedTape {
        val sideA = ArrayList<Track>()
        val sideB = ArrayList<Track>()
        val overflow = ArrayList<Track>()
        var sumA = 0
        var sumB = 0
        for (track in ordered) {
            val dur = durationOf(track)
            val fitsA = sumA + dur <= sideCap
            val fitsB = sumB + dur <= sideCap
            when {
                fitsA && fitsB -> if (sumA <= sumB) {
                    sideA += track
                    sumA += dur
                } else {
                    sideB += track
                    sumB += dur
                }

                fitsA -> {
                    sideA += track
                    sumA += dur
                }

                fitsB -> {
                    sideB += track
                    sumB += dur
                }

                else -> overflow += track
            }
        }
        return BalancedTape(sideA, sideB, overflow, sideCap)
    }

    private fun durationOf(track: Track): Int = (track.duration ?: 0).coerceAtLeast(0)
}

/** Persistent store for mixtapes created on the phone. */
class PhoneMixtapes(
    private val readText: () -> String = { stored },
    private val writeText: (String) -> Unit = { stored = it },
    private val now: () -> Long = System::currentTimeMillis
) {
    fun list(): List<MadeList> {
        val raw = readText()
        if (raw.isBlank()) return emptyList()
        return parseAll(raw).sortedWith(
            compareByDescending<MadeList> { it.changedAt }.thenBy { it.name.lowercase() }
        )
    }

    fun get(id: String): MadeList? = list().find { it.id == id || it.listId == id }

    fun save(tape: MadeList) {
        val current = list().filterNot { it.id == tape.id }
        writeAll(listOf(tape) + current)
    }

    fun delete(id: String): Boolean {
        val current = list()
        val remaining = current.filterNot { it.id == id || it.listId == id }
        if (remaining.size == current.size) return false
        writeAll(remaining)
        return true
    }

    fun create(
        name: String,
        note: String = "",
        minutes: Int = TapeBalancer.DEFAULT_TAPE_MINUTES,
        colour: Int? = null,
        tracks: List<Track>,
        preserveOrder: Boolean = true,
        id: String = UUID.randomUUID().toString()
    ): Pair<MadeList, List<Track>> {
        val cleanName = name.trim().ifEmpty { DEFAULT_NAME }
        val cleanMinutes = minutes.coerceAtLeast(TapeBalancer.MIN_TAPE_MINUTES)
        val balanced = TapeBalancer.balance(tracks, cleanMinutes, preserveOrder)
        val tape = MadeList(
            id = id,
            name = cleanName,
            changedAt = now(),
            sideA = balanced.sideA.map(::toNamedSong),
            sideB = balanced.sideB.map(::toNamedSong),
            tape = MadeList.Tape(note.trim(), cleanMinutes, colour, cover = null)
        )
        save(tape)
        return tape to balanced.overflow
    }

    /** Converts a playlist's [tracks] into a Side A/B mixtape saved in this store. */
    fun fromTracks(
        name: String,
        tracks: List<Track>,
        minutes: Int = TapeBalancer.DEFAULT_TAPE_MINUTES
    ): Pair<MadeList, List<Track>> = create(name = name, minutes = minutes, tracks = tracks)

    /** Resolves a mixtape's Side A and Side B back into an ordered list of [Track]s. */
    fun toTracks(tape: MadeList, available: List<Track>): List<Track> =
        resolve(tape, available).songs

    /** Resolves a stored mixtape by [id] back into an ordered list of [Track]s. */
    fun toTracks(id: String, available: List<Track>): List<Track> =
        get(id)?.let { toTracks(it, available) }.orEmpty()

    fun resolve(list: MadeList, available: List<Track>): FoundList {
        val byTitle = available.groupBy { sortKey(it.title) }
        fun here(song: NamedSong): Track? {
            val same = byTitle[sortKey(song.title)].orEmpty().filter(song::isSame)
            return same.find { it.id == song.trackId } ?: same.firstOrNull()
        }
        val sideA = list.sideA.mapNotNull(::here)
        val sideB = list.sideB.mapNotNull(::here)
        val missing = list.sideA.size + list.sideB.size - sideA.size - sideB.size
        return FoundList(list, sideA, sideB, missing)
    }

    private fun writeAll(tapes: List<MadeList>) {
        val array = JSONArray()
        tapes.forEach { array.put(encode(it)) }
        val root = JSONObject()
            .put("version", SCHEMA_VERSION)
            .put("mixtapes", array)
        writeText(root.toString())
    }

    private fun parseAll(raw: String): List<MadeList> = try {
        val root = JSONObject(raw)
        val version = root.optInt("version", SCHEMA_VERSION)
        if (version > SCHEMA_VERSION) {
            Timber.w("Unsupported phone mixtape store version %d", version)
            emptyList()
        } else {
            val array = root.optJSONArray("mixtapes") ?: return emptyList()
            (0 until array.length()).mapNotNull { i ->
                array.optJSONObject(i)?.let(::decode)
            }
        }
    } catch (e: JSONException) {
        Timber.w(e, "Failed to parse phone mixtapes")
        emptyList()
    }

    private fun encode(list: MadeList): JSONObject = JSONObject()
        .put("id", list.id)
        .put("name", list.name)
        .put("changedAt", list.changedAt)
        .put("sideA", encodeSongs(list.sideA))
        .put("sideB", encodeSongs(list.sideB))
        .apply {
            list.tape?.let { tape ->
                put("note", tape.note)
                put("minutes", tape.minutes)
                putOpt("colour", tape.colour)
            }
        }

    private fun encodeSongs(songs: List<NamedSong>): JSONArray = JSONArray().apply {
        songs.forEach { song ->
            put(
                JSONObject()
                    .put("title", song.title)
                    .putOpt("artist", song.artist)
                    .putOpt("album", song.album)
                    .put("durationSec", song.durationSec)
                    .putOpt("trackId", song.trackId)
            )
        }
    }

    private fun decode(json: JSONObject): MadeList? {
        val id = json.optString("id").trim()
        val name = json.optString("name").trim()
        if (id.isEmpty() || name.isEmpty()) return null
        val minutes = json.optInt("minutes", TapeBalancer.DEFAULT_TAPE_MINUTES)
            .coerceAtLeast(TapeBalancer.MIN_TAPE_MINUTES)
        val colour = if (json.has("colour") &&
            !json.isNull("colour")
        ) {
            json.getInt("colour")
        } else {
            null
        }
        return MadeList(
            id = id,
            name = name,
            changedAt = json.optLong("changedAt", 0L),
            sideA = decodeSongs(json.optJSONArray("sideA")),
            sideB = decodeSongs(json.optJSONArray("sideB")),
            tape = MadeList.Tape(json.optString("note"), minutes, colour, cover = null)
        )
    }

    private fun decodeSongs(array: JSONArray?): List<NamedSong> {
        if (array == null) return emptyList()
        return (0 until array.length()).mapNotNull { i ->
            val obj = array.optJSONObject(i) ?: return@mapNotNull null
            val title = obj.optString("title")
            if (title.isBlank()) return@mapNotNull null
            NamedSong(
                title = title,
                artist = obj.optString("artist").ifEmpty { null },
                album = obj.optString("album").ifEmpty { null },
                durationSec = obj.optInt("durationSec", 0).coerceAtLeast(0),
                trackId = obj.optString("trackId").ifEmpty { null }
            )
        }
    }

    private fun toNamedSong(track: Track) = NamedSong(
        title = track.title.orEmpty(),
        artist = track.artist,
        album = track.album,
        durationSec = (track.duration ?: 0).coerceAtLeast(0),
        trackId = track.id
    )

    companion object {
        private var stored by StringSetting("phone_mixtapes")
        private const val SCHEMA_VERSION = 1
        private const val DEFAULT_NAME = "Mixtape"
    }
}
