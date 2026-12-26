/*
 * LinerNotes.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import java.io.File
import java.io.IOException
import java.security.MessageDigest
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/** [tracks] is empty for the whole album, else "1, 3-5". */
data class LinerCredit(val role: String, val name: String, val tracks: String)

/** A picture of the sleeve; [file] is the kept copy. */
data class LinerImage(val caption: String, val url: String, val file: String = "")

/** A part of the Wikipedia article; the intro has no heading. */
data class LinerStory(val heading: String, val text: String)

/** What is known about an album. Not [found]: no release has exactly this artist and name. */
data class LinerNotes(
    val found: Boolean = true,
    val asked: Long = 0,
    val url: String = "",
    val firstReleased: String = "",
    val edition: String = "",
    val labels: List<String> = emptyList(),
    val credits: List<LinerCredit> = emptyList(),
    val story: List<LinerStory> = emptyList(),
    val storyUrl: String = "",
    val images: List<LinerImage> = emptyList()
)

/** Someone in a role on a track; track 0 is the whole album. */
data class RawCredit(val role: String, val name: String, val track: Int)

object LinerCredits {
    private val ORDER = listOf(
        "Written by",
        "Lyrics",
        "Arranged by",
        "Produced by",
        "Recorded by",
        "Mixed by",
        "Mastered by"
    )
    private val SLEEVE =
        setOf("Art direction", "Design and illustration", "Photography", "Sleeve notes")

    /** One line for a person in a role, with the tracks unless that is all of them. */
    fun group(credits: List<RawCredit>, trackCount: Int): List<LinerCredit> = credits
        .groupBy { it.role to it.name }
        .map { (who, all) ->
            val tracks = all.map { it.track }.distinct().sorted()
            val whole = 0 in tracks || tracks.size >= trackCount
            LinerCredit(who.first, who.second, if (whole) "" else ranges(tracks))
        }
        .sortedWith(compareBy({ place(it.role) }, { it.role.lowercase() }))

    private fun place(role: String): Int {
        val known = ORDER.indexOf(role)
        if (known >= 0) return known
        return if (role in SLEEVE) ORDER.size + 1 else ORDER.size
    }

    private fun ranges(sorted: List<Int>): String {
        val parts = ArrayList<IntRange>()
        for (track in sorted) {
            val last = parts.lastOrNull()
            if (last != null && last.last == track - 1) {
                parts[parts.lastIndex] = last.first..track
            } else {
                parts += track..track
            }
        }
        return parts.joinToString {
            if (it.first ==
                it.last
            ) {
                "${it.first}"
            } else {
                "${it.first}-${it.last}"
            }
        }
    }
}

/** Looked-up notes, a file for each album with its pictures beside it. */
class LinerStore(
    private val folder: File,
    private val now: () -> Long = System::currentTimeMillis
) {
    fun nameOf(artist: String, album: String): String {
        val key = ArtistAlbums.key(artist) + "|" + ArtistAlbums.titleKey(album)
        return MessageDigest.getInstance("SHA-256").digest(key.toByteArray())
            .joinToString("") { "%02x".format(it) }.take(NAME)
    }

    fun picture(file: String) = File(folder, file)

    /** Null when it was never looked up, or was not found long ago. */
    fun kept(artist: String, album: String): LinerNotes? {
        val file = File(folder, nameOf(artist, album) + ".json").takeIf { it.isFile } ?: return null
        val notes = try {
            decode(JSONObject(file.readText()))
        } catch (_: JSONException) {
            return null
        }
        return notes.takeIf { it.found || now() - it.asked < ASK_AGAIN_MS }
    }

    /** Keeps [notes] with its pictures, each fetched by [bytes]. */
    @Throws(IOException::class)
    fun keep(
        artist: String,
        album: String,
        notes: LinerNotes,
        bytes: (String) -> ByteArray?
    ): LinerNotes {
        folder.mkdirs()
        val name = nameOf(artist, album)
        val images = notes.images.mapIndexedNotNull { i, image ->
            val picture = bytes(image.url) ?: return@mapIndexedNotNull null
            image.copy(file = "$name-$i.jpg").also { picture(it.file).writeBytes(picture) }
        }
        val whole = notes.copy(images = images, asked = now())
        val part = File(folder, "$name.part")
        part.writeText(encode(whole).toString())
        if (!part.renameTo(
                File(folder, "$name.json")
            )
        ) {
            throw IOException("Could not keep the notes")
        }
        return whole
    }

    private fun encode(notes: LinerNotes) = JSONObject()
        .put("found", notes.found).put("asked", notes.asked).put("url", notes.url)
        .put("firstReleased", notes.firstReleased).put("edition", notes.edition)
        .put("labels", JSONArray(notes.labels)).put("storyUrl", notes.storyUrl)
        .put("credits", rows(notes.credits) { listOf(it.role, it.name, it.tracks) })
        .put("story", rows(notes.story) { listOf(it.heading, it.text) })
        .put("images", rows(notes.images) { listOf(it.caption, it.url, it.file) })

    private fun decode(json: JSONObject) = LinerNotes(
        found = json.getBoolean("found"),
        asked = json.getLong("asked"),
        url = json.getString("url"),
        firstReleased = json.getString("firstReleased"),
        edition = json.getString("edition"),
        labels = json.getJSONArray("labels").let { all -> List(all.length(), all::getString) },
        credits = json.rows("credits") { LinerCredit(it[0], it[1], it[2]) },
        story = json.rows("story") { LinerStory(it[0], it[1]) },
        storyUrl = json.getString("storyUrl"),
        images = json.rows("images") { LinerImage(it[0], it[1], it[2]) }
    )

    private fun <T> rows(all: List<T>, cells: (T) -> List<String>) =
        JSONArray(all.map { JSONArray(cells(it)) })

    private fun <T> JSONObject.rows(key: String, make: (List<String>) -> T): List<T> {
        val all = getJSONArray(key)
        return List(all.length()) { row ->
            val cells = all.getJSONArray(row)
            make(List(cells.length(), cells::getString))
        }
    }

    private companion object {
        const val NAME = 24
        const val ASK_AGAIN_MS = 30L * 24 * 60 * 60 * 1000
    }
}
