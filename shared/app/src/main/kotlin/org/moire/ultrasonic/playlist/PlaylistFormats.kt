/*
 * PlaylistFormats.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.playlist

import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.Charset
import java.nio.charset.CodingErrorAction

/** One line of a playlist file or a playlist on a server, before it is matched to a song. */
data class PlaylistEntry(
    /** The line as written (after cleaning, before path rules). Null for entries without a file. */
    val path: String? = null,
    val title: String? = null,
    val artist: String? = null,
    val album: String? = null,
    val durationSec: Int? = null,
    val mbid: String? = null,
    /** The id of the song on the server it came from (our own export extension). */
    val songId: String? = null
)

data class ParsedPlaylist(
    val name: String?,
    val entries: List<PlaylistEntry>,
    /** `http://` lines that were left out. */
    val streamsIgnored: Int = 0
)

enum class PlaylistFormat {
    M3U,
    PLS;

    companion object {
        fun fromFileName(name: String): PlaylistFormat =
            if (name.lowercase().endsWith(".pls")) PLS else M3U
    }
}

/** Bytes to text: UTF-8 (with or without BOM) first, then UTF-16 with BOM, else Windows-1252. */
object PlaylistDecoder {
    data class Decoded(val text: String, val charset: Charset)

    private val windows1252: Charset = Charset.forName("windows-1252")

    @Suppress("MagicNumber") // BOM byte values and lengths
    fun decode(bytes: ByteArray): Decoded {
        when {
            bytes.size >= 3 && bytes[0] == 0xEF.toByte() && bytes[1] == 0xBB.toByte() &&
                bytes[2] == 0xBF.toByte() ->
                return Decoded(String(bytes, 3, bytes.size - 3, Charsets.UTF_8), Charsets.UTF_8)

            bytes.size >= 2 && bytes[0] == 0xFF.toByte() && bytes[1] == 0xFE.toByte() ->
                return Decoded(
                    String(bytes, 2, bytes.size - 2, Charsets.UTF_16LE),
                    Charsets.UTF_16LE
                )

            bytes.size >= 2 && bytes[0] == 0xFE.toByte() && bytes[1] == 0xFF.toByte() ->
                return Decoded(
                    String(bytes, 2, bytes.size - 2, Charsets.UTF_16BE),
                    Charsets.UTF_16BE
                )
        }
        // .m3u8 is UTF-8 by definition, but a mislabelled file still gets the fallback.
        return try {
            val text = Charsets.UTF_8.newDecoder()
                .onMalformedInput(CodingErrorAction.REPORT)
                .onUnmappableCharacter(CodingErrorAction.REPORT)
                .decode(ByteBuffer.wrap(bytes))
                .toString()
            Decoded(text, Charsets.UTF_8)
        } catch (@Suppress("SwallowedException") e: CharacterCodingException) {
            Decoded(String(bytes, windows1252), windows1252)
        }
    }

    fun decodeWith(bytes: ByteArray, charset: Charset): String = String(bytes, charset)
}

/** Reads M3U, M3U8 and PLS text. Pure. */
object PlaylistParser {
    fun parse(text: String, format: PlaylistFormat, baseDir: String): ParsedPlaylist {
        // A byte order mark that survived decoding must not become part of the first line.
        val clean = text.removePrefix("\uFEFF")
        return when (format) {
            PlaylistFormat.M3U -> parseM3u(clean, baseDir)
            PlaylistFormat.PLS -> parsePls(clean, baseDir)
        }
    }

    @Suppress("CyclomaticComplexMethod")
    private fun parseM3u(text: String, baseDir: String): ParsedPlaylist {
        val entries = ArrayList<PlaylistEntry>()
        var name: String? = null
        var pending = PlaylistEntry()
        var streams = 0
        // splitting on every line-end style: \r\n, \n and a lone \r
        for (raw in text.split("\r\n", "\n", "\r")) {
            val line = raw.trim()
            when {
                line.isEmpty() -> Unit

                line.startsWith("#EXTINF", ignoreCase = true) -> pending = pending.withExtInf(line)

                line.startsWith("#PLAYLIST:", ignoreCase = true) ->
                    name =
                        line.substringAfter(':').trim().ifEmpty { null }

                line.startsWith("#EXTALB:", ignoreCase = true) ->
                    pending = pending.copy(album = line.substringAfter(':').trim().ifEmpty { null })

                line.startsWith("#EXTART:", ignoreCase = true) ->
                    pending =
                        pending.copy(artist = line.substringAfter(':').trim().ifEmpty { null })

                line.startsWith("#MBID:", ignoreCase = true) ->
                    pending = pending.copy(mbid = line.substringAfter(':').trim().ifEmpty { null })

                line.startsWith("#DISCUS-SONGID:", ignoreCase = true) ->
                    pending =
                        pending.copy(songId = line.substringAfter(':').trim().ifEmpty { null })

                line.startsWith("#") -> Unit

                PlaylistPaths.isStream(line) -> {
                    streams++
                    pending = PlaylistEntry()
                }

                else -> {
                    entries += pending.copy(path = PlaylistPaths.resolve(line, baseDir))
                    pending = PlaylistEntry()
                }
            }
        }
        return ParsedPlaylist(name, entries, streams)
    }

    /** `#EXTINF:<seconds>[ key="v" ...],<Artist - Title>` */
    private fun PlaylistEntry.withExtInf(line: String): PlaylistEntry {
        val body = line.substringAfter(':', "")
        val comma = body.indexOf(',')
        val head = if (comma >= 0) body.substring(0, comma) else body
        val display = if (comma >= 0) body.substring(comma + 1).trim() else ""
        val seconds = head.trim().substringBefore(' ').toDoubleOrNull()?.toInt()?.takeIf { it >= 0 }
        val (artist, title) = splitDisplay(display)
        return copy(
            durationSec = seconds,
            title = title ?: this.title,
            artist =
                artist ?: this.artist
        )
    }

    /** Splits "Artist - Title" on the first " - "; without it the whole text is the title. */
    internal fun splitDisplay(display: String): Pair<String?, String?> {
        if (display.isEmpty()) return null to null
        val at = display.indexOf(ARTIST_SEPARATOR)
        return if (at > 0) {
            display.substring(0, at).trim().ifEmpty { null } to
                display.substring(at + ARTIST_SEPARATOR.length).trim().ifEmpty { null }
        } else {
            null to display
        }
    }

    private fun parsePls(text: String, baseDir: String): ParsedPlaylist {
        val files = HashMap<Int, String>()
        val titles = HashMap<Int, String>()
        val lengths = HashMap<Int, Int>()
        @Suppress("LoopWithTooManyJumpStatements")
        for (raw in text.split("\r\n", "\n", "\r")) {
            val line = raw.trim()
            val eq = line.indexOf('=')
            if (eq <= 0 || line.startsWith("[")) continue
            val key = line.substring(0, eq).trim().lowercase()
            val value = line.substring(eq + 1).trim()
            val number = key.takeLastWhile { it.isDigit() }.toIntOrNull() ?: continue
            when (key.dropLast(number.toString().length)) {
                "file" -> files[number] = value
                "title" -> titles[number] = value
                "length" -> value.toIntOrNull()?.takeIf { it >= 0 }?.let { lengths[number] = it }
            }
        }
        var streams = 0
        val entries = ArrayList<PlaylistEntry>()
        for (n in files.keys.sorted()) {
            val file = files.getValue(n)
            if (PlaylistPaths.isStream(file)) {
                streams++
                continue
            }
            val (artist, title) = splitDisplay(titles[n].orEmpty())
            entries += PlaylistEntry(
                path = PlaylistPaths.resolve(file, baseDir),
                title = title,
                artist = artist,
                durationSec = lengths[n]
            )
        }
        return ParsedPlaylist(null, entries, streams)
    }
}

/** Writes M3U8 (UTF-8, `\n`) and PLS. [pathOf] decides what is written on each entry's file line. */
object PlaylistWriter {
    fun writeM3u8(
        name: String?,
        entries: List<PlaylistEntry>,
        pathOf: (PlaylistEntry) -> String
    ): String {
        val out = StringBuilder("#EXTM3U\n")
        if (!name.isNullOrBlank()) out.append("#PLAYLIST:").append(oneLine(name)).append('\n')
        for (entry in entries) {
            val seconds = entry.durationSec ?: -1
            out.append("#EXTINF:").append(seconds).append(',').append(display(entry)).append('\n')
            entry.mbid?.takeIf {
                it.isNotBlank()
            }?.let { out.append("#MBID:").append(it).append('\n') }
            entry.songId?.takeIf {
                it.isNotBlank()
            }?.let { out.append("#DISCUS-SONGID:").append(oneLine(it)).append('\n') }
            out.append(oneLine(pathOf(entry))).append('\n')
        }
        return out.toString()
    }

    fun writePls(entries: List<PlaylistEntry>, pathOf: (PlaylistEntry) -> String): String {
        val out = StringBuilder("[playlist]\n")
        entries.forEachIndexed { i, entry ->
            val n = i + 1
            out.append("File").append(n).append('=').append(oneLine(pathOf(entry))).append('\n')
            out.append("Title").append(n).append('=').append(display(entry)).append('\n')
            out.append("Length").append(n).append('=').append(entry.durationSec ?: -1).append('\n')
        }
        out.append("NumberOfEntries=").append(entries.size).append("\nVersion=2\n")
        return out.toString()
    }

    private fun display(entry: PlaylistEntry): String {
        val title = entry.title.orEmpty()
        val artist = entry.artist.orEmpty()
        return oneLine(
            if (artist.isNotEmpty() &&
                title.isNotEmpty()
            ) {
                "$artist - $title"
            } else {
                title.ifEmpty { artist }
            }
        )
    }

    private fun oneLine(text: String) = text.replace('\r', ' ').replace('\n', ' ')
}

private const val ARTIST_SEPARATOR = " - "
