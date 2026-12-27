/*
 * DiaryLine.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.diary

import java.time.LocalDate
import java.time.YearMonth
import java.time.format.DateTimeFormatter
import java.time.format.DateTimeParseException
import org.json.JSONArray
import org.json.JSONObject
import org.moire.ultrasonic.discs.LineFile
import org.moire.ultrasonic.discs.SharedLine
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.discs.number
import org.moire.ultrasonic.discs.orWithout
import org.moire.ultrasonic.discs.parsed
import org.moire.ultrasonic.discs.words
import org.moire.ultrasonic.metadata.items

/**
 * A line of the diary of concerts and events (docs/diary.md of Disctop). [json] is all of it, with
 * what this version doesn't know in it.
 */
class DiaryLine(val what: What, val event: String, val picture: String?, val json: JSONObject) :
    SharedLine {
    enum class What(val word: String) { EVENT("event"), SONGS("songs"), PICTURE("picture") }

    override val key get() = listOfNotNull(what.word, event, picture).joinToString("|")
    override val changedAt get() = json.optLong("changedAt")
    override val removed get() = json.optBoolean("removed")
    override val line get() = json.toString()

    /** With [changes] in it; its other fields stay. */
    fun with(changes: JSONObject.() -> Unit) =
        DiaryLine(what, event, picture, JSONObject(line).apply(changes))

    companion object {
        val FILE = LineFile("diary", ::of, DiaryLine::line)
        private val PICTURE_NAME = Regex("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\\.jpg")

        fun blank(what: What, event: String, picture: String? = null) = DiaryLine(
            what,
            event,
            picture,
            JSONObject().put("what", what.word).put("event", event).putOpt("picture", picture)
        )

        private fun of(line: String): DiaryLine? {
            val json = parsed(line)
            val what = What.entries.find { it.word == json?.words("what") }
            val event = json?.words("event")
            if (what == null || event == null) return null
            // A name from another device may not lead to another file.
            val picture = json.words("picture")?.takeIf(PICTURE_NAME::matches)
            val makesSense = when (what) {
                What.EVENT -> json.optBoolean("removed") || DiaryEvent.of(event, json) != null
                What.SONGS -> true
                What.PICTURE -> picture != null
            }
            return DiaryLine(what, event, picture.takeIf { what == What.PICTURE }, json)
                .takeIf { makesSense }
        }
    }
}

/** Dates are as they are remembered: 2026-05-17, 2026-05 or 2026. */
data class DiaryEvent(
    val id: String,
    val kind: String = CONCERT,
    val title: String? = null,
    val artist: String? = null,
    val date: String? = null,
    val endDate: String? = null,
    val venue: String? = null,
    val city: String? = null,
    val seat: String? = null,
    val price: String? = null,
    val with: String? = null,
    val rating: Int? = null,
    val notes: String? = null,
    val addedAt: Long = 0
) {
    val name get() = title ?: artist.orEmpty()

    /** Whether it is still to come. */
    fun isAhead(today: LocalDate) = date != null && date > "$today".take(date.length)

    fun into(json: JSONObject) {
        json.put("kind", kind).orWithout("title", title).orWithout("artist", artist)
            .orWithout("date", date).orWithout("endDate", endDate).orWithout("venue", venue)
            .orWithout("city", city).orWithout("seat", seat).orWithout("price", price)
            .orWithout("with", with).orWithout("rating", rating).orWithout("notes", notes)
            .put("addedAt", addedAt)
    }

    companion object {
        const val CONCERT = "concert"
        private const val BEST = 10
        private const val YEAR = 4
        private const val MONTH = 7

        /** Null without a name. */
        fun of(id: String, json: JSONObject) = DiaryEvent(
            id,
            json.words("kind") ?: "other",
            json.words("title"),
            json.words("artist"),
            json.words("date"),
            json.words("endDate"),
            json.words("venue"),
            json.words("city"),
            json.words("seat"),
            json.words("price"),
            json.words("with"),
            json.number("rating")?.takeIf { it <= BEST },
            json.words("notes"),
            json.optLong("addedAt")
        ).takeIf { it.title != null || it.artist != null }

        /** Newest first, and those without a date last. */
        val ORDER: Comparator<DiaryEvent> =
            compareByDescending<DiaryEvent> { it.date.orEmpty() }.thenByDescending { it.addedAt }

        /** As the phone writes days; null for what is no date. */
        fun shown(date: String?): String? = try {
            when (date?.length) {
                null -> null
                YEAR -> "${date.toInt()}"
                MONTH -> YearMonth.parse(date).format(DateTimeFormatter.ofPattern("LLLL yyyy"))
                else -> TitleText.day(LocalDate.parse(date))
            }
        } catch (@Suppress("SwallowedException") e: DateTimeParseException) {
            null
        } catch (@Suppress("SwallowedException") e: NumberFormatException) {
            null
        }
    }
}

/** One of the songs that were played; [line] is what else is known of it. */
data class DiarySong(
    val title: String,
    val artist: String? = null,
    val isEncore: Boolean = false,
    private val line: String? = null
) {
    private val json by lazy { line?.let(::parsed) ?: JSONObject() }
    val album get() = json.words("album")
    val trackId get() = json.words("trackId")

    /** How it stands in the text that is edited: "Title", or "Title / Artist" for a cover. */
    val text get() = title + artist?.let { SLASH + it }.orEmpty()

    fun json(): JSONObject = JSONObject("$json").put("title", title).orWithout("artist", artist)
        .orWithout("encore", true.takeIf { isEncore })

    companion object {
        private const val SLASH = " / "
        private const val ENCORE = "---"

        fun all(json: JSONObject): List<DiarySong> = json.optJSONArray("songs").items().mapNotNull {
            val title = it.words("title") ?: return@mapNotNull null
            DiarySong(title, it.words("artist"), it.optBoolean("encore"), "$it")
        }

        /** The list as text, one song on each line; those below a line of --- are the encore. */
        fun text(songs: List<DiarySong>): String {
            val first = songs.indexOfFirst { it.isEncore }
            val lines = songs.map { it.text }
            return if (first < 0) {
                lines.joinToString("\n")
            } else {
                (lines.take(first) + ENCORE + lines.drop(first)).joinToString("\n")
            }
        }

        /** The other way round. A line that was there [before] keeps what is known of its song. */
        fun read(text: String, before: List<DiarySong>): List<DiarySong> {
            val left = before.toMutableList()
            var isEncore = false
            return text.lines().map { it.trim() }.filter { it.isNotEmpty() }.mapNotNull { line ->
                if (line.all { it == '-' }) {
                    isEncore = true
                    return@mapNotNull null
                }
                val same = left.find { it.text == line }?.also(left::remove)
                val at = line.lastIndexOf(SLASH)
                val typed = if (at > 0) {
                    DiarySong(line.take(at).trim(), line.drop(at + SLASH.length).trim())
                } else {
                    DiarySong(line)
                }
                (same ?: typed).copy(isEncore = isEncore)
            }
        }

        fun written(songs: List<DiarySong>) = JSONArray(songs.map { it.json() })
    }
}

/** A ticket or photo; [file] is a File or an address, or null while it isn't synced yet. */
data class DiaryPicture(
    val event: String,
    val name: String,
    val isTicket: Boolean,
    val caption: String?,
    val file: Any?
)
