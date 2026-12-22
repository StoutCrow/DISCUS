/*
 * LrcParser.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

/**
 * Reads LRC text: `[mm:ss.xx]line`, several stamps on one line, `[offset:+ms]`, other
 * `[ar:..]` style tags (ignored) and enhanced word stamps `<mm:ss.xx>` (taken out of the text
 * and kept as [LyricLine.words]).
 * A positive offset makes lines appear sooner, as in the LRC specification.
 * Text without any timestamp becomes plain, unsynced lyrics.
 */
object LrcParser {
    private val stamp = Regex("""\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?]""")
    private val wordStamp = Regex("""<(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?>""")
    private val offsetTag = Regex("""^\[offset:\s*([+-]?\d+)\s*]""", RegexOption.IGNORE_CASE)
    private val infoTag = Regex("""^\[[a-zA-Z#]+:.*]\s*$""")

    fun parse(raw: String): LyricsDoc {
        val text = raw.removePrefix("\uFEFF").replace("\r\n", "\n").replace('\r', '\n')
        var offsetMs = 0L
        val timed = ArrayList<LyricLine>()
        val untimed = ArrayList<String>()
        for (line in text.split('\n')) {
            val trimmed = line.trim()
            val offsetMatch = offsetTag.find(trimmed)
            val (stamps, rest) = leadingStamps(trimmed)
            when {
                offsetMatch != null -> offsetMs = offsetMatch.groupValues[1].toLong()

                stamps.isNotEmpty() -> {
                    val (content, words) = splitWords(rest, offsetMs)
                    stamps.forEachIndexed { i, start ->
                        // Word times are absolute, so they belong to the first stamp only.
                        timed += LyricLine(
                            (start - offsetMs).coerceAtLeast(0),
                            content,
                            if (i == 0) words else emptyList()
                        )
                    }
                }

                !infoTag.matches(trimmed) -> untimed += wordStamp.replace(line, "").trimEnd()
            }
        }
        if (timed.isEmpty()) return LyricsDoc.plain(untimed.joinToString("\n"))
        return LyricsDoc(timed.sortedBy { it.timeMs }, synced = true)
    }

    /**
     * The line text with `<mm:ss.xx>` word stamps removed, and where each stamped word starts
     * in that text. Leading and trailing spaces are trimmed with the indexes kept right.
     */
    private fun splitWords(rest: String, offsetMs: Long): Pair<String, List<LyricWord>> {
        val text = StringBuilder()
        val words = ArrayList<LyricWord>()
        var last = 0
        for (match in wordStamp.findAll(rest)) {
            text.append(rest, last, match.range.first)
            val time = toMillis(match.groupValues)
            words += LyricWord(text.length, (time - offsetMs).coerceAtLeast(0))
            last = match.range.last + 1
        }
        text.append(rest, last, rest.length)
        val lead = text.length - text.trimStart().length
        val content = text.trim().toString()
        val (shifted, after) = words
            .map { it.copy(charIndex = (it.charIndex - lead).coerceIn(0, content.length)) }
            .partition { it.charIndex < content.length }
        // A stamp after the last word marks no word to light: it is where that word ends.
        val end = after.firstOrNull()?.timeMs ?: return content to shifted
        return content to shifted.mapIndexed { i, word ->
            if (i == shifted.lastIndex) word.copy(endMs = end) else word
        }
    }

    /** The stamps at the start of [line], in order, and the text after them. */
    private fun leadingStamps(line: String): Pair<List<Long>, String> {
        val stamps = ArrayList<Long>()
        var rest = line
        var match = stamp.find(rest)
        while (match != null && match.range.first == 0) {
            stamps += toMillis(match.groupValues)
            rest = rest.substring(match.range.last + 1).trimStart()
            match = stamp.find(rest)
        }
        return stamps to rest
    }

    /** Groups of a [stamp] or [wordStamp] match: minutes, seconds, fraction. */
    private fun toMillis(groups: List<String>): Long {
        val minutes = groups[1].toLong()
        val seconds = groups[2].toLong()
        val fraction = groups[FRACTION_GROUP]
        val millis = when (fraction.length) {
            0 -> 0L
            1 -> fraction.toLong() * 100
            2 -> fraction.toLong() * 10
            else -> fraction.toLong()
        }
        return (minutes * SECONDS_PER_MINUTE + seconds) * 1000 + millis
    }

    private const val SECONDS_PER_MINUTE = 60

    // Groups of [stamp]: minutes, seconds, fraction.
    private const val FRACTION_GROUP = 3
}
