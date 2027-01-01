/*
 * FileTags.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.tags

import androidx.media3.common.Metadata
import androidx.media3.common.util.UnstableApi
import androidx.media3.extractor.metadata.id3.BinaryFrame
import androidx.media3.extractor.metadata.id3.TextInformationFrame
import androidx.media3.extractor.metadata.vorbis.VorbisComment
import kotlin.math.roundToInt

/** What we read from one file's tags. Null means "the file says nothing about it". */
data class FileTagValues(
    val mbid: String? = null,
    /** 1..5, null for unrated. */
    val rating: Int? = null,
    val playCount: Int? = null
)

/** Converts the rating encodings found in music files to 1..5 stars and back. Pure. */
@Suppress("MagicNumber") // the numbers are the ID3 POPM byte ranges and write values
object RatingMap {
    /** ID3 POPM byte: 0 unrated, 1-31 one star ... 224-255 five. */
    fun fromPopm(byte: Int): Int? = when (byte and 0xFF) {
        0 -> null
        in 1..31 -> 1
        in 32..95 -> 2
        in 96..159 -> 3
        in 160..223 -> 4
        else -> 5
    }

    /** The common write values: 1, 64, 128, 196, 255. */
    fun toPopm(stars: Int?): Int = when (stars) {
        1 -> 1
        2 -> 64
        3 -> 128
        4 -> 196
        5 -> 255
        else -> 0
    }

    /** FMPS_RATING is a float 0.0..1.0; half stars round to the nearest whole star. */
    fun fromFmps(text: String): Int? {
        val value = text.trim().replace(',', '.').toDoubleOrNull() ?: return null
        if (value <= 0.0) return null
        return (value.coerceAtMost(1.0) * STARS).roundToInt().coerceIn(1, STARS)
    }

    fun toFmps(stars: Int?): String = if (stars == null ||
        stars <= 0
    ) {
        "0"
    } else {
        "%.1f".format(java.util.Locale.ROOT, stars / STARS.toDouble())
    }

    /** Vorbis RATING: 0..5 when the value is at most 5, else 0..100 (divide by 20). */
    fun fromVorbis(text: String): Int? {
        val value = text.trim().replace(',', '.').toDoubleOrNull() ?: return null
        if (value <= 0.0) return null
        val stars = if (value <= STARS) value else value / VORBIS_PERCENT_PER_STAR
        return stars.roundToInt().coerceIn(1, STARS)
    }

    private const val STARS = 5
    private const val VORBIS_PERCENT_PER_STAR = 20.0
}

/** Picks MusicBrainz id, rating and play count out of Media3 metadata entries. Pure given the entries. */
@UnstableApi
object TagExtractor {
    private val uuid =
        Regex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")

    @Suppress("CyclomaticComplexMethod", "NestedBlockDepth") // one pass over the frame kinds
    fun fromMetadata(metadata: Metadata): FileTagValues {
        var mbid: String? = null
        var rating: Int? = null
        var ratingPriority = -1
        var playCount: Int? = null
        for (i in 0 until metadata.length()) {
            when (val entry = metadata[i]) {
                is BinaryFrame -> when (entry.id) {
                    "UFID" -> ufidMbid(entry.data)?.let { mbid = mbid ?: it }

                    "PCNT" -> playCount = bigEndian(entry.data)

                    "POPM" -> popm(entry.data)?.let { (priority, stars) ->
                        // A frame with no owner (or ours) beats other players' frames.
                        if (priority > ratingPriority) {
                            ratingPriority = priority
                            rating = stars
                        }
                    }
                }

                is TextInformationFrame -> {
                    val description = entry.description?.uppercase()
                    val value = entry.values.firstOrNull().orEmpty()
                    when {
                        description == "MUSICBRAINZ TRACK ID" -> mbid = mbid ?: value.asMbid()

                        description == "FMPS_RATING" && ratingPriority < FMPS_PRIORITY -> {
                            ratingPriority = FMPS_PRIORITY
                            rating = RatingMap.fromFmps(value)
                        }
                    }
                }

                is VorbisComment -> when (entry.key.uppercase()) {
                    "MUSICBRAINZ_TRACKID" -> mbid = mbid ?: entry.value.asMbid()

                    "FMPS_RATING" -> if (ratingPriority < FMPS_PRIORITY) {
                        ratingPriority = FMPS_PRIORITY
                        rating = RatingMap.fromFmps(entry.value)
                    }

                    "RATING" -> if (ratingPriority < FMPS_PRIORITY) {
                        ratingPriority = FMPS_PRIORITY
                        rating = RatingMap.fromVorbis(entry.value)
                    }
                }
            }
        }
        return FileTagValues(mbid, rating, playCount)
    }

    private fun String.asMbid(): String? = trim().takeIf { uuid.matches(it) }?.lowercase()

    /** UFID owner "http://musicbrainz.org", a NUL, then the id. */
    private fun ufidMbid(data: ByteArray): String? {
        val split = data.indexOf(0)
        if (split < 0) return null
        val owner = String(data, 0, split, Charsets.ISO_8859_1)
        if (!owner.contains("musicbrainz.org")) return null
        return String(data, split + 1, data.size - split - 1, Charsets.ISO_8859_1).asMbid()
    }

    /** POPM: owner email, NUL, rating byte, then a counter. Returns (priority, stars). */
    private fun popm(data: ByteArray): Pair<Int, Int?>? {
        val split = data.indexOf(0)
        if (split < 0 || split + 1 >= data.size) return null
        val owner = String(data, 0, split, Charsets.ISO_8859_1)
        val priority = if (owner.isEmpty()) POPM_NO_OWNER else POPM_OTHER
        return priority to RatingMap.fromPopm(data[split + 1].toInt())
    }

    @Suppress("MagicNumber") // 8 bits per byte, 0xFF mask
    private fun bigEndian(data: ByteArray): Int? {
        if (data.isEmpty() || data.size > MAX_COUNTER_BYTES) return null
        var value = 0L
        for (b in data) value = (value shl 8) or (b.toLong() and 0xFF)
        return value.coerceAtMost(Int.MAX_VALUE.toLong()).toInt()
    }

    private const val POPM_OTHER = 1
    private const val POPM_NO_OWNER = 2
    private const val FMPS_PRIORITY = 3
    private const val MAX_COUNTER_BYTES = 8
}
