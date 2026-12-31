/*
 * TrackKey.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import java.security.MessageDigest
import java.text.Normalizer
import kotlin.math.abs

/**
 * What we know about one song, whatever its source (a server row, an SD-card file, a tag read).
 * Pure data, so the matching rules are tested without a device.
 */
data class TrackIdentity(
    val artist: String? = null,
    val album: String? = null,
    val title: String? = null,
    val durationSec: Int? = null,
    /** MusicBrainz recording id when known. */
    val mbid: String? = null,
    /** Path as the source knows it; only used for the suffix match and as a last-resort key. */
    val path: String? = null
)

/** The canonical id of a song in the overlay: `mb:<mbid>`, `fp:<sha1>` or `pa:<sha1>`. */
@JvmInline
value class TrackKey(val value: String) {
    val isMusicBrainz: Boolean get() = value.startsWith(MB_PREFIX)

    override fun toString(): String = value

    companion object {
        const val MB_PREFIX = "mb:"
        const val FP_PREFIX = "fp:"
        const val PATH_PREFIX = "pa:"
    }
}

/** How sure a link between two identities is. Lower ordinal is stronger. */
enum class MatchTier {
    /** Same MusicBrainz recording id. */
    MBID,

    /** The path ends in the same 3 (or 2) segments, and only one candidate does. */
    PATH_SUFFIX,

    /** Same normalised artist, album and title, duration within [TrackMatcher.STRONG_WINDOW_SEC]. */
    TAGS,

    /** Same normalised artist and title, duration within a wider window: needs a person's yes. */
    WEAK;

    /** True when the link may be made without asking (sync never uses [WEAK]). */
    val isAutomatic: Boolean get() = this != WEAK
}

/** Normalisation shared by the key, the matcher and the playlist importer. */
object TrackText {
    private val spaces = Regex("\\s+")
    private val editionSuffix = Regex(
        "\\s*[(\\[][^)\\]]*(remaster|deluxe|edition|bonus|expanded|anniversary|mono|stereo)" +
            "[^)\\]]*[)\\]]\\s*$",
        RegexOption.IGNORE_CASE
    )

    /** NFC, lower case, trimmed, runs of white space collapsed. */
    fun base(value: String?): String {
        if (value.isNullOrBlank()) return ""
        return Normalizer.normalize(value, Normalizer.Form.NFC)
            .lowercase()
            .trim()
            .replace(spaces, " ")
    }

    fun artist(value: String?): String = base(value).removePrefix("the ")

    /** Like [base] but without bracketed edition words, so "(Remastered 2011)" does not split a song. */
    fun titleOrAlbum(value: String?): String {
        val plain = base(value)
        val stripped = plain.replace(editionSuffix, "").trim()
        return stripped.ifEmpty { plain }
    }

    /** Normalised file name segments: separators unified, percent-free, NFC, lower case. */
    fun pathSegments(path: String?): List<String> {
        if (path.isNullOrBlank()) return emptyList()
        return Normalizer.normalize(path.replace('\\', '/'), Normalizer.Form.NFC)
            .lowercase()
            .split('/')
            .filter { it.isNotEmpty() && it != "." && !(it.length == 2 && it[1] == ':') }
    }
}

/** Builds [TrackKey]s. A key is made once, when a song is first seen, and never changes. */
object TrackKeys {
    private const val BUCKET_SECONDS = 2

    /** Normalised tag text of an identity, joined with `|`, or empty when it has no tags at all. */
    fun fingerprintText(identity: TrackIdentity): String {
        val artist = TrackText.artist(identity.artist)
        val album = TrackText.titleOrAlbum(identity.album)
        val title = TrackText.titleOrAlbum(identity.title)
        if (artist.isEmpty() && album.isEmpty() && title.isEmpty()) return ""
        val bucket = identity.durationSec?.takeIf { it > 0 }?.let { (it + 1) / BUCKET_SECONDS }
        return "$artist|$album|$title|${bucket ?: ""}"
    }

    /** The key for a song seen for the first time, or null when there is nothing to key on. */
    fun create(identity: TrackIdentity): TrackKey? {
        val mbid = identity.mbid?.trim()?.lowercase()?.takeIf { it.isNotEmpty() }
        if (mbid != null) return TrackKey(TrackKey.MB_PREFIX + mbid)
        val fingerprint = fingerprintText(identity)
        if (fingerprint.isNotEmpty()) return TrackKey(TrackKey.FP_PREFIX + sha1(fingerprint))
        val segments = TrackText.pathSegments(identity.path)
        if (segments.isNotEmpty()) {
            return TrackKey(
                TrackKey.PATH_PREFIX + sha1(segments.takeLast(PATH_KEY_SEGMENTS).joinToString("/"))
            )
        }
        return null
    }

    private const val PATH_KEY_SEGMENTS = 3

    private fun sha1(text: String): String = MessageDigest.getInstance("SHA-1")
        .digest(text.toByteArray(Charsets.UTF_8))
        .joinToString("") { "%02x".format(it) }
}

/** Decides whether two identities are the same song. Pure. */
object TrackMatcher {
    const val STRONG_WINDOW_SEC = 2
    const val WEAK_WINDOW_SEC = 5
    private const val SUFFIX_DEEP = 3
    private const val SUFFIX_SHALLOW = 2

    /** The strongest tier that links [a] and [b] by tags, or null. Path suffixes are [suffixMatch]. */
    @Suppress("CyclomaticComplexMethod") // the tier ladder reads best in one place
    fun match(a: TrackIdentity, b: TrackIdentity): MatchTier? {
        val mbA = a.mbid?.trim()?.lowercase().orEmpty()
        val mbB = b.mbid?.trim()?.lowercase().orEmpty()
        if (mbA.isNotEmpty() && mbA == mbB) return MatchTier.MBID

        val title = TrackText.titleOrAlbum(a.title)
        if (title.isEmpty() || title != TrackText.titleOrAlbum(b.title)) return null
        val artist = TrackText.artist(a.artist)
        if (artist.isEmpty() || artist != TrackText.artist(b.artist)) return null

        val gap = durationGap(a.durationSec, b.durationSec)
        val album = TrackText.titleOrAlbum(a.album)
        val sameAlbum = album.isNotEmpty() && album == TrackText.titleOrAlbum(b.album)
        return when {
            sameAlbum && gap != null && gap <= STRONG_WINDOW_SEC -> MatchTier.TAGS

            gap != null && gap <= WEAK_WINDOW_SEC -> MatchTier.WEAK

            // Unknown duration on one side is never enough for an automatic link.
            gap == null -> MatchTier.WEAK

            else -> null
        }
    }

    /**
     * Tier 2: of [candidates] (path to value), the one whose path ends in the same last 3
     * segments, else the same last 2, as [path]. Two or more hits at a level reject that level.
     */
    fun <T> suffixMatch(path: String?, candidates: Map<String, T>): T? {
        val wanted = TrackText.pathSegments(path)
        if (wanted.size < 2) return null
        val parsed = candidates.map { TrackText.pathSegments(it.key) to it.value }
        for (depth in intArrayOf(SUFFIX_DEEP, SUFFIX_SHALLOW)) {
            if (wanted.size < depth) continue
            val tail = wanted.takeLast(depth)
            val hits = parsed.filter { it.first.size >= depth && it.first.takeLast(depth) == tail }
            if (hits.size == 1) return hits[0].second
            if (hits.size > 1) return null
        }
        return null
    }

    private fun durationGap(a: Int?, b: Int?): Int? =
        if (a == null || b == null || minOf(a, b) <= 0) null else abs(a - b)
}
