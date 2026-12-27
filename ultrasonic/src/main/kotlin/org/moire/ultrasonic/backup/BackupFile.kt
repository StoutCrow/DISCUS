/*
 * BackupFile.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.backup

import java.io.ByteArrayOutputStream
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.zip.ZipEntry
import java.util.zip.ZipException
import java.util.zip.ZipInputStream
import java.util.zip.ZipOutputStream
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.NamedSong

/** It isn't a backup, or [isNewer] than this version can read. */
class NotABackup(val isNewer: Boolean) : IOException("Not a backup")

/**
 * A file with what the user made and chose, which Discus and Discus Desktop both write and read
 * (docs/backup.md of the desktop app). It holds no music, and nothing that opens a server.
 */
class BackupFile(val about: JSONObject, private val texts: Map<String, String>) {
    val isFromDesktop get() = about.optString("app") == "disctop"
    val createdAt get() = about.optLong("createdAt")

    /** Null when it was not saved, which is something else than an empty one. */
    fun text(entry: String): String? = texts[entry]

    fun json(entry: String): JSONObject? = try {
        texts[entry]?.let(::JSONObject)
    } catch (@Suppress("SwallowedException") e: JSONException) {
        null
    }

    fun write(target: OutputStream) = ZipOutputStream(target).use { zip ->
        (mapOf(ABOUT to about.toString()) + texts).forEach { (name, text) ->
            zip.putNextEntry(ZipEntry(name))
            zip.write(text.encodeToByteArray())
            zip.closeEntry()
        }
    }

    companion object {
        const val ENDING = ".discusbackup"
        const val LIKES = "likes.json"
        const val PLAYLISTS = "playlists.json"
        const val DISCS = "discs.jsonl"
        const val WISHES = "wishes.jsonl"
        const val TITLES = "titles.jsonl"
        const val NOTES = "title-notes.jsonl"
        const val BELONGINGS = "belongings.jsonl"
        const val DIARY = "diary.jsonl"
        const val HISTORY = "history.jsonl"
        const val PHONE = "discus.json"
        private const val ABOUT = "backup.json"
        private const val TYPE = "discus-backup"
        private const val VERSION = 1

        /** What this app can put back. The rest is for the desktop app. */
        private val KNOWN =
            setOf(
                ABOUT, LIKES, PLAYLISTS, DISCS, WISHES, TITLES, NOTES, BELONGINGS, DIARY, HISTORY,
                PHONE
            )

        private const val MOST_ENTRIES = 20_000
        private const val MEGABYTE = 1024L * 1024
        private const val LARGEST_ENTRY = 64 * MEGABYTE
        private const val LARGEST = 512 * MEGABYTE

        fun nameAt(time: Long): String =
            "Discus " + SimpleDateFormat("yyyy-MM-dd HHmm", Locale.ROOT).format(Date(time)) + ENDING

        fun about(device: String, name: String, createdAt: Long, notSaved: List<String>) =
            JSONObject().put("type", TYPE).put("version", VERSION).put("app", "discus")
                .put("device", device).put("name", name).put("createdAt", createdAt)
                .put("notSaved", JSONArray(notSaved)).put("leftOut", JSONArray())

        /** It can come from anywhere, so nothing in it is trusted, its size least of all. */
        @Throws(IOException::class)
        fun read(source: InputStream): BackupFile = check(
            try {
                unpack(source)
            } catch (@Suppress("SwallowedException") e: ZipException) {
                throw NotABackup(isNewer = false)
            } catch (@Suppress("SwallowedException") e: EOFException) {
                // It was cut off, while it was copied for one.
                throw NotABackup(isNewer = false)
            }
        )

        private fun unpack(source: InputStream): Map<String, String> {
            val texts = HashMap<String, String>()
            var total = 0L
            var count = 0
            ZipInputStream(source).use { zip ->
                generateSequence { zip.nextEntry }.forEach { entry ->
                    if (++count > MOST_ENTRIES) throw IOException("Too many entries")
                    val into = if (entry.name in KNOWN) ByteArrayOutputStream() else null
                    total += copy(zip, into, minOf(LARGEST_ENTRY, LARGEST - total))
                    if (into != null) texts[entry.name] = into.toString("UTF-8")
                }
            }
            return texts
        }

        private fun copy(from: InputStream, into: OutputStream?, most: Long): Long {
            val buffer = ByteArray(DEFAULT_BUFFER_SIZE)
            var size = 0L
            while (true) {
                val read = from.read(buffer)
                if (read < 0) return size
                size += read
                if (size > most) throw IOException("Too large")
                into?.write(buffer, 0, read)
            }
        }

        private fun check(texts: Map<String, String>): BackupFile {
            val about = BackupFile(JSONObject(), texts).json(ABOUT)
            if (about?.optString("type") != TYPE) throw NotABackup(isNewer = false)
            if (about.optInt("version", VERSION) > VERSION) throw NotABackup(isNewer = true)
            return BackupFile(about, texts - ABOUT)
        }
    }
}

/** A song in a backup: one of a server by its id, one on the phone by its [file]. */
class SavedSong(val named: NamedSong, private val file: String?) {
    /** The same song among those of a server; none when it isn't certain. */
    fun onServer(songs: List<Track>): Track? {
        val same = songs.filter(named::isSame)
        return same.find { it.id == named.trackId } ?: same.singleOrNull()
    }

    /** The same song among the files on the phone. */
    fun onPhone(songs: List<Track>): Track? = file?.let { wanted ->
        songs.find { it.path.orEmpty().endsWith("/$wanted", ignoreCase = true) }
    } ?: songs.find(named::isSame)

    companion object {
        private const val MUSIC = "/Music/"

        fun json(track: Track): JSONObject = JSONObject()
            .put("title", track.title.orEmpty())
            .putOpt("artist", track.artist)
            .putOpt("album", track.album)
            .put("durationSec", track.duration ?: 0)
            .apply {
                if (isSdTrackId(track.id)) {
                    val path = track.path.orEmpty()
                    if (MUSIC in path) put("file", path.substringAfter(MUSIC))
                } else {
                    put("trackId", track.id)
                }
            }

        fun list(tracks: List<Track>) =
            JSONArray(tracks.filter { !it.title.isNullOrBlank() }.map(::json))

        fun of(json: JSONObject): SavedSong? {
            val named = NamedSong(
                json.words("title") ?: return null,
                json.words("artist"),
                json.words("album"),
                json.optInt("durationSec"),
                json.words("trackId")
            )
            val file = json.words("file")?.replace('\\', '/')
            return SavedSong(named, file?.takeIf { ".." !in it.split('/') && it[0] != '/' })
        }
    }
}

internal fun JSONObject.words(key: String): String? =
    if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }

internal fun JSONObject.objects(key: String): List<JSONObject> = optJSONArray(key).let { list ->
    (0 until (list?.length() ?: 0)).mapNotNull { list?.optJSONObject(it) }
}

internal fun JSONObject.strings(key: String): List<String> = optJSONArray(key).let { list ->
    (0 until (list?.length() ?: 0)).mapNotNull { list?.optString(it) }.filter { it.isNotBlank() }
}

internal fun JSONObject.songs(key: String): List<SavedSong> = objects(key).mapNotNull(SavedSong::of)
