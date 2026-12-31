/*
 * ReleaseKind.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import androidx.annotation.StringRes
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track

/**
 * Classifies a music release into Album, EP, Single, Live, or Compilation.
 * Explicit release-type tags take precedence over track count and duration heuristics.
 */
enum class ReleaseKind(val label: String) {
    ALBUM("Album"),
    EP("EP"),
    SINGLE("Single"),
    LIVE("Live"),
    COMPILATION("Compilation");

    /** Short badge shown on cards/headers for non-standard album releases. */
    val badgeLabel: String?
        get() = when (this) {
            EP, SINGLE, LIVE, COMPILATION -> label
            ALBUM -> null
        }

    companion object {
        private const val EP_MAX_DURATION_SECONDS = 30 * 60
        private val epPattern = Regex("""\bE\.?P\.?\b|[\(\[]\s*EP\s*[\)\]]|-\s*EP\b""", RegexOption.IGNORE_CASE)
        private val singlePattern = Regex(
            """[\(\[]\s*Single\s*[\)\]]|-\s*Single\b|\bSingle\s+Version\b""",
            RegexOption.IGNORE_CASE
        )
        private val livePattern = Regex(
            """[\(\[]\s*Live\b[^\)\]]*[\)\]]|\bLive\s+(at|in|from|on)\b|\bUnplugged\b""",
            RegexOption.IGNORE_CASE
        )
        private val compilationPattern = Regex(
            """\b(Compilation|Greatest\s+Hits|Best\s+Of|Anthology|The\s+Collection)\b""",
            RegexOption.IGNORE_CASE
        )

        /**
         * Classifies a release using explicit [releaseType] tag first, then [texts] hints,
         * then [trackCount] (1-2 = Single, 3-6 = EP, 7+ = Album) and [durationSeconds] (< 30 min = EP).
         */
        fun classify(
            trackCount: Int? = null,
            durationSeconds: Int? = null,
            releaseType: String? = null,
            vararg texts: String?
        ): ReleaseKind {
            parseExplicitType(releaseType)?.let { return it }
            parseTextHints(*texts)?.let { return it }

            val tracks = trackCount?.takeIf { it > 0 }
            val seconds = durationSeconds?.takeIf { it > 0 }

            if (tracks != null && tracks <= 2) return SINGLE
            if (tracks != null && tracks in 3..6) return EP
            if (seconds != null && seconds < EP_MAX_DURATION_SECONDS && (tracks == null || tracks <= 6)) {
                return EP
            }
            if (tracks != null && tracks >= 7) return ALBUM
            if (seconds != null && seconds < EP_MAX_DURATION_SECONDS) return EP
            return ALBUM
        }

        fun of(album: MusicDirectory.Child, tracks: List<Track> = emptyList()): ReleaseKind {
            val count = tracks.size.takeIf { it > 0 } ?: album.songCount?.toInt()
            val duration = tracks.sumOf { it.duration ?: 0 }.takeIf { it > 0 } ?: album.duration
            return classify(
                trackCount = count,
                durationSeconds = duration,
                releaseType = null,
                album.title,
                album.album,
                album.name,
                album.genre
            )
        }

        private fun parseExplicitType(releaseType: String?): ReleaseKind? {
            val normalized = releaseType?.trim()?.lowercase()?.takeIf { it.isNotEmpty() } ?: return null
            return when {
                normalized == "ep" || normalized == "extended play" -> EP
                normalized == "single" -> SINGLE
                normalized == "live" -> LIVE
                normalized == "compilation" || normalized == "greatest hits" ||
                    normalized == "best of" || normalized == "anthology" -> COMPILATION
                normalized == "album" || normalized == "lp" -> ALBUM
                else -> null
            }
        }

        private fun parseTextHints(vararg texts: String?): ReleaseKind? {
            val combined = texts.filterNotNull().filter { it.isNotBlank() }.joinToString(" ")
            if (combined.isBlank()) return null
            return when {
                singlePattern.containsMatchIn(combined) -> SINGLE
                epPattern.containsMatchIn(combined) -> EP
                livePattern.containsMatchIn(combined) -> LIVE
                compilationPattern.containsMatchIn(combined) -> COMPILATION
                else -> null
            }
        }
    }
}

/** D-pad filter chips for TV Albums and Artist discography views. */
enum class ReleaseFilter(@param:StringRes val labelRes: Int) {
    ALL(R.string.tv_filter_all),
    ALBUMS(R.string.tv_filter_albums),
    EPS(R.string.tv_filter_eps),
    SINGLES(R.string.tv_filter_singles);

    fun matches(kind: ReleaseKind): Boolean = when (this) {
        ALL -> true
        ALBUMS -> kind == ReleaseKind.ALBUM || kind == ReleaseKind.LIVE || kind == ReleaseKind.COMPILATION
        EPS -> kind == ReleaseKind.EP
        SINGLES -> kind == ReleaseKind.SINGLE
    }
}
