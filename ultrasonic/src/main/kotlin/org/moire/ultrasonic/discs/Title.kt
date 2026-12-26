/*
 * Title.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import org.json.JSONException
import org.json.JSONObject

/** What a [Title] is, with the [formats] it comes in: how they are written, and shown. */
enum class TitleKind(val word: String, val formats: Map<String, String>) {
    MOVIE(
        "movie",
        mapOf(
            "dvd" to "DVD",
            "bluray" to "Blu-ray",
            "4k" to "4K Blu-ray",
            "vhs" to "VHS",
            "laserdisc" to "LaserDisc"
        )
    ),
    GAME(
        "game",
        listOf(
            "PlayStation", "PlayStation 2", "PlayStation 3", "PlayStation 4", "PlayStation 5",
            "PSP", "PS Vita", "Xbox", "Xbox 360", "Xbox One", "Xbox Series X", "NES", "SNES",
            "Nintendo 64", "GameCube", "Wii", "Wii U", "Switch", "Switch 2", "Game Boy",
            "Game Boy Color", "Game Boy Advance", "Nintendo DS", "Nintendo 3DS", "Mega Drive",
            "Saturn", "Dreamcast", "PC"
        ).associateWith { it }
    )
}

/**
 * A movie or video game that is owned on a disc, tape or cartridge. [line] is how it was written,
 * with what this version doesn't know in it.
 */
data class Title(
    val kind: TitleKind,
    val format: String,
    val name: String,
    val year: Int? = null,
    val barcode: String? = null,
    val addedAt: Long = 0,
    val changedAt: Long = 0,
    val removed: Boolean = false,
    val line: String? = null
) {
    /** Remakes share a name, so the year is part of it. */
    val key get() = listOf(kind.word, plain(format), plain(name), year ?: "").joinToString("|")

    /** A format of a later version is shown as it is written. */
    val formatName get() = kind.formats[format] ?: format

    private fun plain(text: String) = Disc.plain(text).ifEmpty { text.trim() }
}

data class SteamGame(val appId: Long, val name: String)

/** The files with [Title]s and Steam games (docs/owned-discs.md of Disctop). */
object TitleFile {
    const val TITLES = "titles"
    const val STEAM = "steam"
    private const val VERSION = 1

    /** [odd] are the lines that say nothing to this version; they are kept as they are. */
    class Content(val titles: List<Title>, val odd: List<String>)

    fun text(device: DiscDevice, titles: Collection<Title>, odd: List<String> = emptyList()) = (
        listOf(
            JSONObject().put("type", "discus-$TITLES").put("version", VERSION)
                .put("device", device.id()).put("name", device.name).toString()
        ) + titles.map { it.line ?: written(it) } + odd
        ).joinToString("\n", postfix = "\n")

    /** Null when it isn't such a file, or one of a newer version. */
    fun read(text: String): Content? {
        val lines = lines(text, TITLES) ?: return null
        val (known, odd) = lines.map { it to title(it) }.partition { it.second != null }
        return Content(known.mapNotNull { it.second }, odd.map { it.first })
    }

    fun games(text: String): List<SteamGame>? = lines(text, STEAM)?.mapNotNull { line ->
        val json = parsed(line) ?: return@mapNotNull null
        val id = json.optLong("appId").takeIf { it > 0 } ?: return@mapNotNull null
        json.words("title")?.let { SteamGame(id, it) }
    }

    /** As it goes in the file; what is unknown in the line that it had stays. */
    fun written(title: Title): String = (title.line?.let(::parsed) ?: JSONObject())
        .put("kind", title.kind.word)
        .put("format", title.format)
        .put("title", title.name)
        .orWithout("year", title.year)
        .orWithout("barcode", title.barcode)
        .put("addedAt", title.addedAt)
        .put("changedAt", title.changedAt)
        .orWithout("removed", true.takeIf { title.removed })
        .toString()

    private fun JSONObject.orWithout(key: String, value: Any?) =
        apply { if (value == null) remove(key) else put(key, value) }

    fun title(line: String): Title? {
        val json = parsed(line) ?: return null
        return Title(
            TitleKind.entries.find { it.word == json.words("kind") } ?: return null,
            json.words("format") ?: return null,
            json.words("title") ?: return null,
            json.optInt("year").takeIf { it > 0 },
            json.words("barcode"),
            json.optLong("addedAt"),
            json.optLong("changedAt"),
            json.optBoolean("removed"),
            line
        )
    }

    private fun lines(text: String, kind: String): List<String>? {
        val lines = text.removePrefix("\uFEFF").lines()
        val header = parsed(lines.first()) ?: return null
        val isOne = header.optString("type") == "discus-$kind"
        if (!isOne || header.optInt("version") != VERSION) return null
        return lines.drop(1).filter { it.isNotBlank() }
    }

    private fun parsed(line: String): JSONObject? = try {
        JSONObject(line)
    } catch (@Suppress("SwallowedException") e: JSONException) {
        null
    }

    private fun JSONObject.words(key: String) =
        if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }
}
