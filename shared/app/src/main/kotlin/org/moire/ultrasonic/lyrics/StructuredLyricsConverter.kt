/*
 * StructuredLyricsConverter.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import org.moire.ultrasonic.api.subsonic.models.LyricCueLine
import org.moire.ultrasonic.api.subsonic.models.StructuredLyrics

/**
 * Picks the best document of a getLyricsBySongId answer: a synced one if there is one,
 * else the first; unsynced lines are the fallback. The API's offset (positive = sooner)
 * is applied to the line and word times. Translations and pronunciations are left out.
 */
fun List<StructuredLyrics>.toLyricsDoc(): LyricsDoc? {
    val main = filter { it.kind == null || it.kind == "main" }
    val chosen = main.firstOrNull { it.synced && it.line.any { l -> l.start != null } }
        ?: main.firstOrNull()
        ?: return null
    val synced = chosen.synced && chosen.line.all { it.start != null }
    // The main singer comes first, so this keeps that one where a line has several.
    val cues = chosen.cueLine.distinctBy { it.index }.associateBy { it.index }
    val lines = chosen.line.mapIndexed { i, line ->
        if (synced) {
            LyricLine(
                (line.start!! - chosen.offset).coerceAtLeast(0),
                line.value,
                cues[i]?.wordsIn(line.value, chosen.offset).orEmpty()
            )
        } else {
            LyricLine(0, line.value)
        }
    }
    val doc = LyricsDoc(if (synced) lines.sortedBy { it.timeMs } else lines, synced)
    return doc.takeUnless { it.isEmpty }
}

/**
 * The word times, placed in the [text] of the whole line. That text also holds what other
 * singers sing; without this singer's part in it the times cannot be placed and are dropped.
 */
private fun LyricCueLine.wordsIn(text: String, offset: Long): List<LyricWord> {
    val from = text.indexOf(value)
    if (from < 0 || cue.isEmpty()) return emptyList()
    val bytes = value.toByteArray()
    fun shift(time: Long) = (time - offset).coerceAtLeast(0)
    val words = cue.map {
        val before = String(bytes, 0, it.byteStart.coerceIn(0, bytes.size))
        LyricWord(from + before.length, shift(it.start), it.end?.let(::shift))
    }
    // The other singers' text after this part lights up with its end, not during its last word.
    val rest = words.last().endMs?.takeIf { from + value.length < text.length }
        ?.let { LyricWord(from + value.length, it, it) }
    return words + listOfNotNull(rest)
}
