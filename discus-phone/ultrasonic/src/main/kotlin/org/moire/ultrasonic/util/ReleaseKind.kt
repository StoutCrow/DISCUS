/*
 * ReleaseKind.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import androidx.annotation.StringRes
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Album

/**
 * Classifies a music release into Album, EP, Single, Live, or Compilation.
 */
enum class ReleaseKind(val label: String) {
    ALBUM("Album"),
    EP("EP"),
    SINGLE("Single"),
    LIVE("Live"),
    COMPILATION("Compilation");

    /** Short badge label shown on Album & Artist views for EPs and Singles. */
    val badge: String?
        get() = when (this) {
            EP -> "EP"
            SINGLE -> "Single"
            else -> null
        }

    companion object {
        private const val SINGLE_MAX_TRACKS = 2L
        private const val EP_MAX_TRACKS = 6L
        private const val EP_MAX_DURATION_SEC = 30 * 60

        private val epTagPattern = Regex(
            """[\[(]\s*EP\s*[\])]|\s[-–]\s*EP\b|\bEP$""",
            RegexOption.IGNORE_CASE
        )
        private val singleTagPattern = Regex(
            """[\[(]\s*Single\s*[\])]|\s[-–]\s*Single\b""",
            RegexOption.IGNORE_CASE
        )
        private val compilationPattern = Regex(
            """\b(greatest\s+hits|best\s+of|anthology|compilation|complete\s+singles|essential|collection)\b""",
            RegexOption.IGNORE_CASE
        )

        fun classify(
            album: Album,
            explicitTags: Collection<String> = emptyList()
        ): ReleaseKind = classify(
            songCount = album.songCount,
            durationSec = album.duration,
            title = album.title ?: album.album ?: album.name,
            genre = album.genre,
            path = album.path,
            explicitTags = explicitTags
        )

        fun classify(
            songCount: Long?,
            durationSec: Int?,
            title: String? = null,
            genre: String? = null,
            path: String? = null,
            explicitTags: Collection<String> = emptyList()
        ): ReleaseKind {
            fromExplicitTags(explicitTags)?.let { return it }

            val name = title.orEmpty().trim()
            if (EditionTags.detect(title = name, path = path).contains(EditionTag.LIVE)) {
                return LIVE
            }
            if (compilationPattern.containsMatchIn(name) ||
                genre.orEmpty().contains("compilation", ignoreCase = true)
            ) {
                return COMPILATION
            }
            if (epTagPattern.containsMatchIn(name)) return EP
            if (singleTagPattern.containsMatchIn(name)) return SINGLE

            val tracks = songCount?.takeIf { it > 0 }
            val seconds = durationSec?.takeIf { it > 0 }

            return when {
                tracks != null && tracks <= SINGLE_MAX_TRACKS -> SINGLE
                tracks != null && tracks <= EP_MAX_TRACKS ->
                    if (seconds != null && seconds >= EP_MAX_DURATION_SEC) ALBUM else EP
                tracks != null -> ALBUM
                seconds != null && seconds < EP_MAX_DURATION_SEC -> EP
                else -> ALBUM
            }
        }

        private fun fromExplicitTags(tags: Collection<String>): ReleaseKind? {
            if (tags.isEmpty()) return null
            val normalized = tags.map { it.trim().lowercase() }.filter { it.isNotEmpty() }
            return when {
                normalized.any { it == "single" } -> SINGLE
                normalized.any { it == "ep" } -> EP
                normalized.any { it == "live" } -> LIVE
                normalized.any { it == "compilation" || it == "comp" } -> COMPILATION
                normalized.any { it == "album" || it == "lp" } -> ALBUM
                else -> null
            }
        }
    }
}

/** Filter pill options for Albums and Artist views. */
enum class ReleaseFilter(@StringRes val labelRes: Int) {
    ALL(R.string.release_filter_all),
    ALBUMS(R.string.release_filter_albums),
    EPS(R.string.release_filter_eps),
    SINGLES(R.string.release_filter_singles);

    fun matches(kind: ReleaseKind): Boolean = when (this) {
        ALL -> true
        ALBUMS -> kind == ReleaseKind.ALBUM || kind == ReleaseKind.LIVE || kind == ReleaseKind.COMPILATION
        EPS -> kind == ReleaseKind.EP
        SINGLES -> kind == ReleaseKind.SINGLE
    }
}
