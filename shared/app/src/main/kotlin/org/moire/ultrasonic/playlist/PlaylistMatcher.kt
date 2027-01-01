/*
 * PlaylistMatcher.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.playlist

import org.moire.ultrasonic.sync.MatchTier
import org.moire.ultrasonic.sync.TrackIdentity
import org.moire.ultrasonic.sync.TrackMatcher
import org.moire.ultrasonic.sync.TrackText

/** A song a playlist entry can be matched to. [ref] is whatever the caller wants back (a key, an id). */
data class LibraryTrack(val ref: String, val identity: TrackIdentity)

/** The match of one playlist entry. [tier] null means no match; WEAK needs a person's yes. */
data class EntryMatch(val entry: PlaylistEntry, val ref: String?, val tier: MatchTier?) {
    val isMissing: Boolean get() = ref == null
    val needsReview: Boolean get() = tier == MatchTier.WEAK
}

/**
 * Matches playlist entries to library songs in the order of the spec: MusicBrainz id, exact
 * path (after the path rules), path suffix (3 then 2 segments, rejected when ambiguous), tags,
 * then the weak tier. First hit wins. Built once per library list and used for a whole playlist.
 */
class PlaylistMatcher(private val tracks: List<LibraryTrack>) {
    private val byMbid = HashMap<String, LibraryTrack>()
    private val byPath = HashMap<String, MutableList<LibraryTrack>>()
    private val bySuffix3 = HashMap<String, MutableList<LibraryTrack>>()
    private val bySuffix2 = HashMap<String, MutableList<LibraryTrack>>()
    private val byTitle = HashMap<String, MutableList<LibraryTrack>>()

    init {
        for (track in tracks) {
            track.identity.mbid?.trim()?.lowercase()?.takeIf {
                it.isNotEmpty()
            }?.let { byMbid.putIfAbsent(it, track) }
            val segments = TrackText.pathSegments(track.identity.path)
            if (segments.isNotEmpty()) {
                byPath.getOrPut(segments.joinToString("/")) { ArrayList() } += track
                if (segments.size >=
                    2
                ) {
                    bySuffix2.getOrPut(segments.takeLast(2).joinToString("/")) {
                        ArrayList()
                    } +=
                        track
                }
                if (segments.size >= SUFFIX_DEEP) {
                    bySuffix3.getOrPut(segments.takeLast(SUFFIX_DEEP).joinToString("/")) {
                        ArrayList()
                    } +=
                        track
                }
            }
            val title = TrackText.titleOrAlbum(track.identity.title)
            if (title.isNotEmpty()) byTitle.getOrPut(title) { ArrayList() } += track
        }
    }

    fun match(entries: List<PlaylistEntry>, rules: List<PathRule> = emptyList()): List<EntryMatch> =
        entries.map { matchOne(it, rules) }

    @Suppress("CyclomaticComplexMethod", "NestedBlockDepth", "ReturnCount")
    fun matchOne(entry: PlaylistEntry, rules: List<PathRule> = emptyList()): EntryMatch {
        val wanted = TrackIdentity(
            artist = entry.artist,
            album = entry.album,
            title = entry.title,
            durationSec = entry.durationSec,
            mbid = entry.mbid,
            path = entry.path?.let { PathRules.apply(it, rules) }
        )
        wanted.mbid?.trim()?.lowercase()?.takeIf { it.isNotEmpty() }?.let { id ->
            byMbid[id]?.let { return EntryMatch(entry, it.ref, MatchTier.MBID) }
        }
        val segments = TrackText.pathSegments(wanted.path)
        if (segments.isNotEmpty()) {
            val exact = byPath[segments.joinToString("/")]
            // An exact full path is as good as a suffix hit; two volumes with one path stay ambiguous.
            if (exact?.size == 1) return EntryMatch(entry, exact[0].ref, MatchTier.PATH_SUFFIX)
            suffixHit(segments)?.let { return EntryMatch(entry, it.ref, MatchTier.PATH_SUFFIX) }
        }
        val title = TrackText.titleOrAlbum(wanted.title)
        if (title.isNotEmpty()) {
            var weak: LibraryTrack? = null
            for (candidate in byTitle[title].orEmpty()) {
                when (TrackMatcher.match(wanted, candidate.identity)) {
                    MatchTier.MBID, MatchTier.TAGS -> return EntryMatch(
                        entry,
                        candidate.ref,
                        MatchTier.TAGS
                    )

                    MatchTier.WEAK -> if (weak == null) weak = candidate

                    else -> Unit
                }
            }
            weak?.let { return EntryMatch(entry, it.ref, MatchTier.WEAK) }
        }
        return EntryMatch(entry, null, null)
    }

    private fun suffixHit(segments: List<String>): LibraryTrack? {
        if (segments.size >= SUFFIX_DEEP) {
            val hits = bySuffix3[segments.takeLast(SUFFIX_DEEP).joinToString("/")].orEmpty()
            if (hits.size == 1) return hits[0]
            if (hits.size > 1) return null
        }
        if (segments.size >= 2) {
            val hits = bySuffix2[segments.takeLast(2).joinToString("/")].orEmpty()
            if (hits.size == 1) return hits[0]
        }
        return null
    }
}

private const val SUFFIX_DEEP = 3
