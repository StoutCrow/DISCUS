package org.moire.ultrasonic.api.subsonic.models

/** OpenSubsonic `lyricsList`, the answer of `getLyricsBySongId`. */
data class LyricsList(val structuredLyrics: List<StructuredLyrics> = emptyList())

/**
 * One lyrics document. [offset] is in milliseconds; a positive offset makes the lines
 * appear sooner (the same meaning as the LRC `[offset:]` tag). [synced] lyrics carry a
 * [LyricLine.start] in milliseconds.
 */
data class StructuredLyrics(
    val displayArtist: String = "",
    val displayTitle: String = "",
    val lang: String = "",
    val offset: Long = 0,
    val synced: Boolean = false,
    val line: List<LyricLine> = emptyList()
)

data class LyricLine(val start: Long? = null, val value: String = "")
