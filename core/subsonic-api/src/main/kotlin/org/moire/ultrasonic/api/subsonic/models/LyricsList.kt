package org.moire.ultrasonic.api.subsonic.models

/** OpenSubsonic `lyricsList`, the answer of `getLyricsBySongId`. */
data class LyricsList(val structuredLyrics: List<StructuredLyrics> = emptyList())

/**
 * One lyrics document. [offset] is in milliseconds; a positive offset makes the lines
 * appear sooner (the same meaning as the LRC `[offset:]` tag). [synced] lyrics carry a
 * [LyricLine.start] in milliseconds. Servers with songLyrics version 2 add [kind] (main,
 * translation or pronunciation) and word times in [cueLine].
 */
data class StructuredLyrics(
    val displayArtist: String = "",
    val displayTitle: String = "",
    val lang: String = "",
    val offset: Long = 0,
    val synced: Boolean = false,
    val line: List<LyricLine> = emptyList(),
    val kind: String? = null,
    val cueLine: List<LyricCueLine> = emptyList()
)

data class LyricLine(val start: Long? = null, val value: String = "")

/**
 * The word times of [StructuredLyrics.line] number [index]. A line with several singers has
 * one of these for each; the main singer comes first.
 */
data class LyricCueLine(
    val index: Int = 0,
    val value: String = "",
    val cue: List<LyricCue> = emptyList()
)

/** A word or syllable; [byteStart] is its place in the UTF-8 bytes of [LyricCueLine.value]. */
data class LyricCue(val start: Long = 0, val end: Long? = null, val byteStart: Int = 0)
