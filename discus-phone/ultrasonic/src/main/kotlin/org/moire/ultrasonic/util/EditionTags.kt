/*
 * EditionTags.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

/**
 * Version/edition tags inferred from album, track, or pressing metadata.
 */
enum class EditionTag(val label: String) {
    ORIGINAL("Original"),
    REMASTER("Remaster"),
    LIVE("Live"),
    VINYL_RIP("Vinyl Rip")
}

object EditionTags {
    private val vinylRipPattern = Regex(
        """\b(vinyl[\s_-]*rip|needle[\s_-]*drop|lp[\s_-]*rip|pbthal)\b|[\[(]\s*vinyl(\s+rip)?\s*[\])]""",
        RegexOption.IGNORE_CASE
    )
    private val remasterPattern = Regex(
        """\b(remaster(?:ed)?|reissue|anniversary\s+edition|deluxe\s+edition|expanded\s+edition)\b|[\[(]\s*\d{4}\s+mix\s*[\])]""",
        RegexOption.IGNORE_CASE
    )
    private val livePattern = Regex(
        """\b(live\s+(?:at|from|in|on)\b|unplugged\b)|[\[(]\s*live(?:\s+(?:at|from|in|\d{4}))?\s*[\])]|\s-\s*live$""",
        RegexOption.IGNORE_CASE
    )
    private val originalPattern = Regex(
        """\b(original\s+(?:master|mix|release|pressing|album)|1st\s+pressing)\b|[\[(]\s*original\s*[\])]""",
        RegexOption.IGNORE_CASE
    )

    /**
     * Detects edition tags from any combination of title, album, path, or edition note.
     */
    fun detect(
        title: String? = null,
        album: String? = null,
        path: String? = null,
        editionNote: String? = null
    ): List<EditionTag> {
        val sources = listOfNotNull(title, album, path, editionNote).filter { it.isNotBlank() }
        if (sources.isEmpty()) return emptyList()
        val combined = sources.joinToString(" | ")
        val found = mutableListOf<EditionTag>()
        if (originalPattern.containsMatchIn(combined)) found += EditionTag.ORIGINAL
        if (remasterPattern.containsMatchIn(combined)) found += EditionTag.REMASTER
        if (livePattern.containsMatchIn(combined)) found += EditionTag.LIVE
        if (vinylRipPattern.containsMatchIn(combined)) found += EditionTag.VINYL_RIP
        return found
    }

    /**
     * Formats clean display badges for ActionSheet headers and album track subtitles.
     * When [artistIntent] is enabled on an album/track without alternate edition tags,
     * surfaces an "Original" master badge.
     */
    fun badges(
        tags: List<EditionTag>,
        artistIntent: Boolean,
        includeOriginalFallback: Boolean = false
    ): List<String> {
        if (tags.isNotEmpty()) return tags.map { it.label }
        return if (artistIntent && includeOriginalFallback) {
            listOf(EditionTag.ORIGINAL.label)
        } else {
            emptyList()
        }
    }
}
