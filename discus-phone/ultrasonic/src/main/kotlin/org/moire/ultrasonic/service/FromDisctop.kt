/*
 * FromDisctop.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.io.IOException
import kotlin.math.abs
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.diary.Diary
import org.moire.ultrasonic.diary.DiaryLine
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.CoroutinePatterns
import timber.log.Timber

/** A song as the shared files name it: ids and paths differ between the PC and the phone. */
data class NamedSong(
    val title: String,
    val artist: String?,
    val album: String?,
    val durationSec: Int,
    val trackId: String?
) {
    /** The rule of the shared history: the server's id if the title agrees, else names and length. */
    fun isSame(track: Track): Boolean {
        if (sortKey(track.title) != sortKey(title)) return false
        if (trackId != null && trackId == track.id) return true
        val length = track.duration ?: 0
        return sortKey(track.artist) == sortKey(artist) && sortKey(track.album) == sortKey(album) &&
            (length == 0 || durationSec == 0 || abs(length - durationSec) <= LENGTH_SLACK)
    }

    private companion object {
        const val LENGTH_SLACK = 3
    }
}

/**
 * A transition made in Disctop. There the second song starts at [inAt] over the end of the first,
 * which is left at [outAt], and both play for [length]. This app has one player: the first song
 * fades out over the first half and the second fades in over the other half, at the same moments.
 */
data class MadeTransition(
    val from: NamedSong,
    val to: NamedSong,
    val outAt: Long,
    val inAt: Long,
    val length: Long,
    /** Shuffle, too, plays the second song right after the first. */
    val always: Boolean = false
) {
    private val half = length / 2

    /** Where the second song is entered. */
    val enterAt = inAt + half

    /** Where a first song of [duration] is left; before its end, or the next would start by itself. */
    fun leaveAt(duration: Long?): Long {
        val planned = outAt + half
        return if (duration == null) planned else minOf(planned, duration - END_SLACK)
    }

    /** How loud the first song is at [position]. */
    fun fadeOut(position: Long, duration: Long?): Float {
        val leave = leaveAt(duration)
        if (half <= 0 || position <= leave - half) return 1f
        return ((leave - position).toFloat() / half).coerceIn(0f, 1f)
    }

    /** How loud the second song is at [position]; null once it is all there, or was moved away. */
    fun fadeIn(position: Long): Float? {
        if (half <= 0 || position >= enterAt + half || position < enterAt - SEEK_SLACK) return null
        return ((position - enterAt).toFloat() / half).coerceIn(0f, 1f)
    }

    /** Whether the moment to leave is long over, because the user moved on past it. */
    fun isMissed(position: Long, duration: Long?) = position > leaveAt(duration) + SEEK_SLACK

    private companion object {
        const val END_SLACK = 100L
        const val SEEK_SLACK = 1_000L
    }
}

/** What one PC made. Only that PC writes the file; null when it isn't one this version can read. */
class MadeFile(
    val device: String,
    val transitions: List<MadeTransition>,
    val lists: List<SmartList>,
    val made: List<MadeList>
) {
    companion object {
        private const val TYPE = "discus-made"
        private const val VERSION = 1
        private const val SECOND = 1_000
        private const val HEX = 16
        private val COLOUR = Regex("#[0-9a-fA-F]{6}")

        fun isMade(file: String) =
            file.startsWith("made-") && file.endsWith(".json") && "sync-conflict" !in file

        fun parse(text: String): MadeFile? = try {
            val json = JSONObject(text)
            val version = json.optInt("version", VERSION)
            if (json.optString("type") != TYPE || version > VERSION) {
                null
            } else {
                MadeFile(
                    json.optString("device"),
                    json.optJSONArray("transitions").mapObjects(::transition),
                    json.optJSONArray("smartPlaylists").mapObjects(SmartList::of),
                    json.optJSONArray("mixtapes").mapObjects(::mixtape) +
                        json.optJSONArray("playlists").mapObjects(::playlist)
                )
            }
        } catch (e: JSONException) {
            Timber.i(e, "A file from Disctop is not all here yet")
            null
        }

        private fun transition(json: JSONObject): MadeTransition? {
            val from = json.optJSONObject("from")?.let(::song) ?: return null
            val to = json.optJSONObject("to")?.let(::song) ?: return null
            val times = listOf("outAt", "inAt", "length").map { json.optDouble(it, 0.0) }
            if (times.any { it.isInfinite() || it < 0 }) return null
            val (outAt, inAt, length) = times.map { (it * SECOND).toLong() }
            return MadeTransition(from, to, outAt, inAt, length, json.optBoolean("always"))
        }

        private fun playlist(json: JSONObject): MadeList? = MadeList(
            json.text("id") ?: return null,
            json.text("name") ?: return null,
            json.optLong("changedAt"),
            json.optJSONArray("songs").mapObjects(::song)
        )

        private fun mixtape(json: JSONObject): MadeList? {
            val minutes = json.optInt("minutes").takeIf { it > 0 } ?: return null
            return playlist(json)?.copy(
                sideA = json.optJSONArray("sideA").mapObjects(::song),
                sideB = json.optJSONArray("sideB").mapObjects(::song),
                tape = MadeList.Tape(
                    json.text("note").orEmpty(),
                    minutes,
                    json.text("color")?.takeIf(COLOUR::matches)?.drop(1)?.toInt(HEX),
                    json.text("cover")?.takeIf(::isCover)
                )
            )
        }

        private fun isCover(name: String) =
            name.endsWith(".jpg") && listOf("/", "\\", "..").none { it in name }

        private fun song(json: JSONObject): NamedSong? {
            return NamedSong(
                json.text("title") ?: return null,
                json.text("artist"),
                json.text("album"),
                json.optInt("durationSec"),
                json.text("trackId")
            )
        }

        private fun <T> JSONArray?.mapObjects(read: (JSONObject) -> T?): List<T> =
            (0 until (this?.length() ?: 0)).mapNotNull { this?.optJSONObject(it)?.let(read) }

        private fun JSONObject.text(key: String) =
            if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }
    }
}

/** The transitions, playlists and mixtapes of the user's PCs, from the folder they share. Read only. */
class FromDisctop(
    private val httpClient: OkHttpClient = OkHttpClient(),
    private val phoneMixtapes: PhoneMixtapes = PhoneMixtapes(),
    private val musicVideos: MusicVideos = MusicVideos(),
    private val diary: Diary? = null,
    private val folder: () -> HistoryFolder?
) : CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.IO) {
    private class Read(val entry: HistoryFolder.Entry, val file: MadeFile)

    private val files = HashMap<String, Read>()

    @Volatile
    var transitions: List<MadeTransition> = emptyList()
        private set

    @Volatile
    var lists: List<SmartList> = emptyList()
        private set

    @Volatile
    var made: List<MadeList> = emptyList()
        private set

    fun refresh() {
        launch { read() }
    }

    /** Blocks. What can't be read now, or is only half here, stays as it was. */
    @Synchronized
    fun read() {
        val shared = folder()
        if (shared == null) {
            files.clear()
        } else {
            try {
                pull(shared)
            } catch (e: IOException) {
                Timber.i(e, "Nothing from Disctop could be read")
            } catch (e: SecurityException) {
                Timber.w(e, "The shared folder may not be used any more")
            }
        }
        val all = files.values.map { it.file }.distinctBy { it.device }
        transitions = all.flatMap { it.transitions }
        lists = all.flatMap { it.lists }.distinctBy { it.id }
        made = all.flatMap { it.made }.sortedByDescending { it.changedAt }.distinctBy { it.listId }
    }

    private fun pull(shared: HistoryFolder) {
        val there = shared.files().filter { MadeFile.isMade(it.name) }
        files.keys.retainAll(there.mapTo(HashSet()) { it.name })
        there.forEach { entry ->
            val last = files[entry.name]?.entry
            if (last?.size == entry.size && last.changedAt == entry.changedAt) return@forEach
            MadeFile.parse(shared.read(entry.name))?.let { files[entry.name] = Read(entry, it) }
        }
    }

    /** Which of [songs] must follow which, by their places, for the pairs that shuffle keeps. */
    fun links(songs: List<Track>): Map<Int, Int> {
        val pairs = transitions.filter { it.always }
        val byTitle = songs.indices.groupBy { sortKey(songs[it].title) }
        fun placesOf(song: NamedSong) =
            byTitle[sortKey(song.title)].orEmpty().filter { song.isSame(songs[it]) }
        return buildMap {
            pairs.forEach { pair ->
                val second = placesOf(pair.to).firstOrNull() ?: return@forEach
                placesOf(pair.from).firstOrNull { it != second }?.let { putIfAbsent(it, second) }
            }
        }
    }

    fun transition(from: Track?, to: Track?): MadeTransition? {
        if (from == null || to == null) return null
        return transitions.find { it.from.isSame(from) && it.to.isSame(to) }
    }

    /**
     * Exchanges manifest snapshots with Disctop over LAN or Tailscale (`GET`/`POST /sync/manifests`)
     * and merges [PhoneMixtapes], [MusicVideos], and [Diary] entries.
     */
    fun syncManifests(baseUrl: String): Boolean {
        val root = baseUrl.trim().trimEnd('/')
        if (root.isEmpty()) return false
        val endpoint = "$root/sync/manifests"
        var synced = false

        try {
            val getRequest = Request.Builder().url(endpoint).get().build()
            httpClient.newCall(getRequest).execute().use { response ->
                if (response.isSuccessful) {
                    val body = response.body?.string().orEmpty()
                    if (body.isNotBlank()) {
                        mergeManifests(JSONObject(body))
                    }
                    synced = true
                }
            }
        } catch (e: IOException) {
            Timber.i(e, "Failed to GET manifests from %s", endpoint)
        } catch (e: JSONException) {
            Timber.w(e, "Invalid manifest JSON from %s", endpoint)
        }

        try {
            val payload = buildManifestPayload().toString()
                .toRequestBody("application/json; charset=utf-8".toMediaType())
            val postRequest = Request.Builder().url(endpoint).post(payload).build()
            httpClient.newCall(postRequest).execute().use { response ->
                if (response.isSuccessful) {
                    val body = response.body?.string().orEmpty()
                    if (body.isNotBlank()) {
                        mergeManifests(JSONObject(body))
                    }
                    synced = true
                }
            }
        } catch (e: IOException) {
            Timber.i(e, "Failed to POST manifests to %s", endpoint)
        } catch (e: JSONException) {
            Timber.w(e, "Invalid manifest response JSON from %s", endpoint)
        }

        return synced
    }

    private fun buildManifestPayload(): JSONObject {
        val mixtapesJson = JSONArray().apply {
            phoneMixtapes.list().forEach { tape -> put(encodeMixtape(tape)) }
        }
        val videosJson = JSONArray().apply {
            musicVideos.list().forEach { link ->
                put(
                    JSONObject()
                        .put("songKey", link.songKey)
                        .putOpt("localUri", link.localUri)
                        .putOpt("serverUrl", link.serverUrl)
                        .put("mode", link.mode.key)
                        .putOpt("title", link.title)
                )
            }
        }
        val diaryJson = JSONArray().apply {
            diary?.state?.value?.lines?.forEach { line -> put(line.json) }
        }
        return JSONObject()
            .put("phoneMixtapes", mixtapesJson)
            .put("musicVideos", videosJson)
            .put("diary", diaryJson)
    }

    private fun mergeManifests(root: JSONObject) {
        root.optJSONArray("phoneMixtapes")?.let(::mergeMixtapes)
        root.optJSONArray("musicVideos")?.let(::mergeMusicVideos)
        root.optJSONArray("diary")?.let(::mergeDiary)
    }

    private fun mergeMixtapes(array: JSONArray) {
        val existingById = phoneMixtapes.list().associateBy { it.id }
        for (i in 0 until array.length()) {
            val obj = array.optJSONObject(i) ?: continue
            val remote = decodeMixtape(obj) ?: continue
            val local = existingById[remote.id]
            if (local == null || remote.changedAt > local.changedAt) {
                phoneMixtapes.save(remote)
            }
        }
    }

    private fun mergeMusicVideos(array: JSONArray) {
        for (i in 0 until array.length()) {
            val obj = array.optJSONObject(i) ?: continue
            val songKey = obj.optString("songKey").trim()
            if (songKey.isEmpty()) continue
            val remoteLocalUri = obj.optString("localUri").takeIf {
                !obj.isNull("localUri") &&
                    it.isNotBlank()
            }
            val remoteServerUrl = obj.optString("serverUrl").takeIf {
                !obj.isNull("serverUrl") &&
                    it.isNotBlank()
            }
            val remoteTitle = obj.optString("title").takeIf {
                !obj.isNull("title") &&
                    it.isNotBlank()
            }
            val remoteMode = VideoSourceMode.fromKey(
                obj.optString("mode").takeIf {
                    it.isNotBlank()
                }
            )
            val existing = musicVideos.get(songKey)
            if (existing == null) {
                musicVideos.save(
                    MusicVideoLink(
                        songKey = songKey,
                        localUri = remoteLocalUri,
                        serverUrl = remoteServerUrl,
                        mode = remoteMode,
                        title = remoteTitle
                    )
                )
            } else {
                val merged = existing.copy(
                    localUri = existing.localUri ?: remoteLocalUri,
                    serverUrl = existing.serverUrl ?: remoteServerUrl,
                    title = existing.title ?: remoteTitle
                )
                if (merged != existing) {
                    musicVideos.save(merged)
                }
            }
        }
    }

    private fun mergeDiary(array: JSONArray) {
        val target = diary ?: return
        val lines = (0 until array.length()).mapNotNull { i ->
            val obj = array.optJSONObject(i) ?: return@mapNotNull null
            DiaryLine.FILE.one(obj.toString())
        }
        if (lines.isNotEmpty()) {
            target.bring(lines)
        }
    }

    private fun encodeMixtape(list: MadeList): JSONObject = JSONObject()
        .put("id", list.id)
        .put("name", list.name)
        .put("changedAt", list.changedAt)
        .put("sideA", encodeNamedSongs(list.sideA))
        .put("sideB", encodeNamedSongs(list.sideB))
        .apply {
            list.tape?.let { tape ->
                put("note", tape.note)
                put("minutes", tape.minutes)
                putOpt("colour", tape.colour)
            }
        }

    private fun encodeNamedSongs(songs: List<NamedSong>): JSONArray = JSONArray().apply {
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

    private fun decodeMixtape(json: JSONObject): MadeList? {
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
            sideA = decodeNamedSongs(json.optJSONArray("sideA")),
            sideB = decodeNamedSongs(json.optJSONArray("sideB")),
            tape = MadeList.Tape(json.optString("note"), minutes, colour, cover = null)
        )
    }

    private fun decodeNamedSongs(array: JSONArray?): List<NamedSong> {
        if (array == null) return emptyList()
        return (0 until array.length()).mapNotNull { i ->
            val obj = array.optJSONObject(i) ?: return@mapNotNull null
            val title = obj.optString("title").trim()
            if (title.isEmpty()) return@mapNotNull null
            NamedSong(
                title = title,
                artist = obj.optString("artist").takeIf {
                    !obj.isNull("artist") && it.isNotBlank()
                },
                album = obj.optString("album").takeIf { !obj.isNull("album") && it.isNotBlank() },
                durationSec = obj.optInt("durationSec", 0),
                trackId = obj.optString("trackId").takeIf {
                    !obj.isNull("trackId") &&
                        it.isNotBlank()
                }
            )
        }
    }
}
