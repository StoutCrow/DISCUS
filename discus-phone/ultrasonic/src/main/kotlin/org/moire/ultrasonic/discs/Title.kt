/*
 * Title.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import org.json.JSONObject

/**
 * What a [Title] is, with the [formats] it comes in: how they are written, and shown. Of an [ITEM]
 * the format is the name of the user's collection it belongs to.
 */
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
    ),
    BOOK(
        "book",
        mapOf(
            "paperback" to "Paperback",
            "hardcover" to "Hardcover",
            "issue" to "Single issue",
            "ebook" to "E-book",
            "audiobook" to "Audiobook"
        )
    ),
    BOARDGAME("boardgame", mapOf("game" to "Game", "expansion" to "Expansion")),
    CONSOLE(
        "console",
        mapOf("console" to "Console", "handheld" to "Handheld", "accessory" to "Accessory")
    ),
    TECH(
        "tech",
        mapOf(
            "phone" to "Phone",
            "computer" to "Computer",
            "tablet" to "Tablet",
            "player" to "Player",
            "audio" to "Audio",
            "other" to "Other"
        )
    ),
    CARD(
        "card",
        listOf(
            "Pok\u00E9mon", "Magic: The Gathering", "Yu-Gi-Oh!", "One Piece", "Lorcana",
            "Digimon", "Star Wars: Unlimited", "Baseball", "Basketball", "Football", "Hockey",
            "Soccer"
        ).associateWith { it }
    ),
    ITEM("item", emptyMap());

    /** Whether the user may type a format that isn't one of [formats]. */
    val isOpen get() = this == GAME || this == CARD || this == ITEM

    /** The others are only rated. */
    val hasStatus get() = this == MOVIE || this == GAME || this == BOOK || this == BOARDGAME

    val hasMaker get() = this == BOOK || this == BOARDGAME || isDevice

    /** Two kinds in the files, and one shelf. */
    val isDevice get() = this == CONSOLE || this == TECH

    /** A phone or a console is not rated. A rating from before stays in the file. */
    val hasRating get() = !isDevice

    /** The kind whose shelf has this one. */
    val shelf get() = if (this == CONSOLE) TECH else this

    /** All there are to choose from on its shelf. */
    val shelfFormats get() = if (isDevice) CONSOLE.formats + TECH.formats else formats

    /** The kind that a new thing of this [format] on the same shelf is saved as. */
    fun withFormat(format: String) = when {
        !isDevice -> this
        format in CONSOLE.formats -> CONSOLE
        else -> TECH
    }
}

/**
 * Something on a shelf that isn't music. [line] is how it was written, with what this version
 * doesn't know in it.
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
    /** The authors of a book, or who made it. */
    val by: String? = null,
    /** A comic, graphic novel or manga. */
    val isComic: Boolean = false,
    val pages: Int? = null,
    /** Open Library's number for the picture of a book. */
    val cover: Int? = null,
    val count: Int = 1,
    val details: Map<TitleDetail, String> = emptyMap(),
    /** The name of the user's own photo of it. */
    val photo: String? = null,
    override val changedAt: Long = 0,
    override val removed: Boolean = false,
    override val line: String? = null
) : SharedLine {
    /** Remakes share a name, so the year is part of it. */
    override val key
        get() = listOf(kind.word, normed(format), normed(name), year ?: "").joinToString("|")

    /** A format of a later version is shown as it is written. */
    val formatName get() = kind.formats[format] ?: format

    val named get() = Named(kind, name, year, format.takeIf { kind == TitleKind.ITEM })

    val coverAddress
        get() = cover?.let { "https://covers.openlibrary.org/b/id/$it-M.jpg?default=false" }
}

/** By which the devices tell whether two names are the same. */
internal fun normed(text: String) = Disc.plain(text).ifEmpty { text.trim() }

/** A game of a Steam account, with the [minutes] it was played there if Steam tells. */
data class SteamGame(val appId: Long, val name: String, val minutes: Long = 0) {
    /** Steam gives no year. */
    val named get() = Named(TitleKind.GAME, name, null)
}

/** A movie, book or game, whatever it is on; an item is one of its [collection]. */
data class Named(
    val kind: TitleKind,
    val name: String,
    val year: Int?,
    val collection: String? = null
) {
    val nameKey
        get() = listOfNotNull(kind.word, collection?.let(::normed), normed(name)).joinToString("|")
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
        .orWithout("comic", true.takeIf { title.isComic })
        .put("format", title.format)
        .put("title", title.name)
        .orWithout("year", title.year)
        .orWithout("barcode", title.barcode)
        .orWithout("by", title.by)
        .orWithout("pages", title.pages)
        .orWithout("cover", title.cover)
        .orWithout("count", title.count.takeIf { it > 1 })
        .apply { TitleDetail.entries.forEach { orWithout(it.word, title.details[it]) } }
        .orWithout("photo", title.photo)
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
            json.number("year"),
            json.words("barcode"),
            json.optLong("addedAt"),
            isTv = kind == TitleKind.MOVIE && json.optBoolean("tv"),
            by = json.words("by"),
            isComic = kind == TitleKind.BOOK && json.optBoolean("comic"),
            pages = json.number("pages"),
            cover = json.number("cover"),
            count = json.number("count") ?: 1,
            details = TitleDetail.allIn(json),
            photo = json.words("photo"),
            changedAt = json.optLong("changedAt"),
            removed = json.optBoolean("removed"),
            line = line
        )
    }
}

internal fun JSONObject.number(key: String) = optInt(key).takeIf { it > 0 }

internal fun JSONObject.titleKind() = TitleKind.entries.find { it.word == words("kind") }
