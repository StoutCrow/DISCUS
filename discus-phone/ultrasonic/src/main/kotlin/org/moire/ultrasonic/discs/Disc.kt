/*
 * Disc.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import androidx.annotation.PluralsRes
import androidx.annotation.StringRes
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.R

enum class DiscFormat(
    val word: String,
    @param:StringRes val title: Int,
    @param:PluralsRes val count: Int
) {
    RECORD("record", R.string.disc_record, R.plurals.n_records),
    CD("cd", R.string.disc_cd, R.plurals.n_cds),
    TAPE("tape", R.string.disc_tape, R.plurals.n_tapes);

    companion object {
        fun of(word: String?) = entries.find { it.word == word }
    }
}

/** One record, CD or tape that is owned or wished for, as the user's devices share it. */
data class Disc(
    val format: DiscFormat,
    val artist: String,
    val album: String,
    val year: Int? = null,
    val barcode: String? = null,
    val releaseId: String? = null,
    val addedAt: Long = 0,
    val changedAt: Long = 0,
    val removed: Boolean = false,
    /** As it was read: what is in it that this version does not know is kept. */
    val line: String? = null
) {
    /** The same for the disc and the digital album, and for all pressings of it. */
    val albumKey: String get() = keyOf(artist, album)
    val key: Pair<DiscFormat, String> get() = format to albumKey

    companion object {
        fun keyOf(artist: String?, album: String): String {
            val name = plain(album)
            // A name of symbols only, such as "+", would come out empty.
            return plain(artist) + "|" + name.ifEmpty { album.trim() }
        }

        /** Letters and digits only, by which the devices tell what is the same. */
        fun plain(text: String?) = text.orEmpty().filter(Char::isLetterOrDigit).lowercase()

        /** A UPC and the same number with zeros in front are one barcode. */
        fun sameCode(code: String?) = code?.trimStart('0')?.takeIf { it.isNotEmpty() }
    }
}

/** The barcodes that were looked up for an album. */
class AlbumCodes(val artist: String, val album: String, val codes: List<Pair<String, DiscFormat?>>)

/** The files in which devices share discs (docs/owned-discs.md and wish-list.md of Disctop). */
enum class DiscFile(val folder: String, private val prefix: String, private val type: String) {
    OWNED("discs", "discs", "discus-discs"),
    WISHES("wishes", "wishes", "discus-wishes"),
    CODES("wishes", "barcodes", "discus-barcodes");

    fun nameOf(device: String) = "$prefix-$device.jsonl"

    fun isOne(file: String) =
        file.startsWith("$prefix-") && file.endsWith(".jsonl") && "sync-conflict" !in file

    fun text(device: String, name: String, discs: Collection<Disc>): String {
        val header = JSONObject().put("type", type).put("version", VERSION)
            .put("device", device).put("name", name)
        val lines = discs.sortedWith(compareBy({ it.addedAt }, { it.albumKey })).map(::line)
        return (listOf(header.toString()) + lines).joinToString("\n", postfix = "\n")
    }

    /** Null when it isn't such a file, or one of a newer version. */
    fun discs(text: String): List<Disc>? = lines(text)?.mapNotNull(::disc)

    fun codes(text: String): List<AlbumCodes>? = lines(text)?.mapNotNull(::albumCodes)

    private fun lines(text: String): List<JSONObject>? {
        val lines = text.removePrefix("\uFEFF").lines()
        val header = parsed(lines.first()) ?: return null
        if (header.optString("type") != type || header.optInt("version") != VERSION) return null
        return lines.drop(1).mapNotNull(::parsed)
    }

    companion object {
        private const val VERSION = 1

        private fun line(disc: Disc) = (disc.line?.let(::parsed) ?: JSONObject())
            .put("format", disc.format.word)
            .put("artist", disc.artist)
            .put("album", disc.album)
            .orWithout("year", disc.year)
            .orWithout("barcode", disc.barcode)
            .orWithout("releaseId", disc.releaseId)
            .put("addedAt", disc.addedAt)
            .put("changedAt", disc.changedAt)
            .orWithout("removed", true.takeIf { disc.removed })
            .toString()

        private fun disc(json: JSONObject): Disc? {
            return Disc(
                DiscFormat.of(json.text("format")) ?: return null,
                json.text("artist").orEmpty(),
                json.text("album") ?: return null,
                json.optInt("year").takeIf { it > 0 },
                json.text("barcode"),
                json.text("releaseId"),
                json.optLong("addedAt"),
                json.optLong("changedAt"),
                json.optBoolean("removed"),
                json.toString()
            )
        }

        private fun albumCodes(json: JSONObject): AlbumCodes? {
            val album = json.text("album") ?: return null
            val codes = json.optJSONArray("codes") ?: JSONArray()
            return AlbumCodes(
                json.text("artist").orEmpty(),
                album,
                (0 until codes.length()).mapNotNull { codes.optJSONObject(it) }
                    .mapNotNull { code ->
                        code.text("barcode")?.let { it to DiscFormat.of(code.text("format")) }
                    }
            )
        }

        private fun parsed(line: String): JSONObject? = try {
            JSONObject(line)
        } catch (@Suppress("SwallowedException") e: JSONException) {
            null
        }

        private fun JSONObject.text(key: String) =
            if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }
    }
}
