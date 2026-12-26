/*
 * Title.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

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
            "laserdisc" to "LaserDisc",
            "digital" to "Digital"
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
    /** A show, or a season of one. */
    val isTv: Boolean = false,
    override val changedAt: Long = 0,
    override val removed: Boolean = false,
    override val line: String? = null
) : SharedLine {
    /** Remakes share a name, so the year is part of it. */
    override val key
        get() = listOf(kind.word, normed(format), normed(name), year ?: "").joinToString("|")

    /** A format of a later version is shown as it is written. */
    val formatName get() = kind.formats[format] ?: format

    val named get() = Named(kind, name, year)
}

/** By which the devices tell whether two names are the same. */
internal fun normed(text: String) = Disc.plain(text).ifEmpty { text.trim() }

/** A game of a Steam account, with the [minutes] it was played there if Steam tells. */
data class SteamGame(val appId: Long, val name: String, val minutes: Long = 0) {
    /** Steam gives no year. */
    val named get() = Named(TitleKind.GAME, name, null)
}

/** A movie, show or game, whatever it is on. */
data class Named(val kind: TitleKind, val name: String, val year: Int?) {
    val nameKey get() = "${kind.word}|${normed(name)}"
}

/** The files with [Title]s, [TitleNote]s and Steam games (docs/owned-discs.md of Disctop). */
object TitleFile {
    val TITLES = LineFile("titles", ::title, ::written)
    val NOTES = LineFile("title-notes", TitleNote::of, TitleNote::written)
    const val STEAM = "steam"

    fun games(text: String): List<SteamGame>? = linesOf(text, STEAM)?.mapNotNull { line ->
        val json = parsed(line) ?: return@mapNotNull null
        val id = json.optLong("appId").takeIf { it > 0 } ?: return@mapNotNull null
        json.words("title")?.let { SteamGame(id, it, json.minutes()) }
    }

    private fun written(title: Title): String = (title.line?.let(::parsed) ?: JSONObject())
        .put("kind", title.kind.word)
        .orWithout("tv", true.takeIf { title.isTv })
        .put("format", title.format)
        .put("title", title.name)
        .orWithout("year", title.year)
        .orWithout("barcode", title.barcode)
        .put("addedAt", title.addedAt)
        .put("changedAt", title.changedAt)
        .orWithout("removed", true.takeIf { title.removed })
        .toString()

    private fun title(line: String): Title? {
        val json = parsed(line) ?: return null
        val kind = json.titleKind() ?: return null
        return Title(
            kind,
            json.words("format") ?: return null,
            json.words("title") ?: return null,
            json.optInt("year").takeIf { it > 0 },
            json.words("barcode"),
            json.optLong("addedAt"),
            kind == TitleKind.MOVIE && json.optBoolean("tv"),
            json.optLong("changedAt"),
            json.optBoolean("removed"),
            line
        )
    }
}

internal fun JSONObject.titleKind() = TitleKind.entries.find { it.word == words("kind") }
