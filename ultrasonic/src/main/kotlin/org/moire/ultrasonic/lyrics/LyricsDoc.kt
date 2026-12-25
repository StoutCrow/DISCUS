/*
 * LyricsDoc.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

/**
 * One line of lyrics; [timeMs] is the start time for synced lyrics and 0 otherwise. [words]
 * holds enhanced-LRC word times when the file has them, in order.
 */
data class LyricLine(val timeMs: Long, val text: String, val words: List<LyricWord> = emptyList())

/**
 * A word (or syllable) that starts at [charIndex] in its line's text, sung from [timeMs] to
 * [endMs]; without an end it lasts until the next word.
 */
data class LyricWord(val charIndex: Int, val timeMs: Long, val endMs: Long? = null)

/** Whole characters of a synced line that are sung; see [sungFraction]. */
fun sungChars(line: LyricLine, nextStartMs: Long?, positionMs: Long): Int =
    sungFraction(line, nextStartMs, positionMs).toInt()

/**
 * How much of a synced line is sung, as a position in its text from 0 to its length; the
 * fraction is how far through the next character the singer is. Uses the line's word times
 * when it has them; otherwise it sweeps evenly by letters for as long as [estimatedMs] says.
 */
fun sungFraction(line: LyricLine, nextStartMs: Long?, positionMs: Long): Float {
    val length = line.text.length
    if (length == 0 || positionMs < line.timeMs) return 0f
    val words = line.words
    if (words.isNotEmpty()) {
        val current = words.indexOfLast { it.timeMs <= positionMs }
        if (current < 0) return 0f
        val word = words[current]
        val nextWord = words.getOrNull(current + 1)
        val chars = (nextWord?.charIndex ?: length) - word.charIndex
        val capMs = word.timeMs + chars * MAX_MS_PER_CHAR
        val endMs = word.endMs ?: nextWord?.timeMs
            ?: minOf(nextStartMs ?: Long.MAX_VALUE, capMs)
        return word.charIndex + share(chars, positionMs - word.timeMs, endMs - word.timeMs)
    }
    return share(length, positionMs - line.timeMs, line.estimatedMs(nextStartMs))
}

/**
 * How long a line without word times is probably sung: up to just before the next one, or less
 * when that is far away. Measured on some 5,700 lines with word times; Discus Desktop does the same.
 */
internal fun LyricLine.estimatedMs(nextStartMs: Long?): Long {
    val most = text.length * ESTIMATED_MS_PER_CHAR
    val gap = nextStartMs?.let { ((it - timeMs) * SUNG_SHARE).toLong() } ?: most
    return minOf(gap, most).coerceAtLeast(0)
}

private const val ESTIMATED_MS_PER_CHAR = 130L
private const val SUNG_SHARE = 0.95

/** [chars] scaled by [elapsed] / [span], clamped to 0..chars. */
private fun share(chars: Int, elapsed: Long, span: Long): Float {
    if (span <= 0 || elapsed >= span) return chars.toFloat()
    return (chars * elapsed.toDouble() / span).toFloat().coerceIn(0f, chars.toFloat())
}

/** Slowest pace of a last word that has no end time, per character. */
const val MAX_MS_PER_CHAR = 90L

/**
 * The lyrics of one song. For [synced] lyrics [lines] are sorted by time and offsets are
 * already applied; unsynced lyrics are plain lines in reading order.
 */
data class LyricsDoc(val lines: List<LyricLine>, val synced: Boolean) {
    val isEmpty: Boolean get() = lines.none { it.text.isNotBlank() }

    /**
     * Index of the line being sung at [positionMs] (the last line that has started), or -1
     * before the first line and for unsynced lyrics. Binary search, so it is cheap to call
     * a few times a second.
     */
    fun lineIndexAt(positionMs: Long): Int {
        if (!synced || lines.isEmpty()) return -1
        var low = 0
        var high = lines.lastIndex
        var found = -1
        while (low <= high) {
            val mid = (low + high) ushr 1
            if (lines[mid].timeMs <= positionMs) {
                found = mid
                low = mid + 1
            } else {
                high = mid - 1
            }
        }
        return found
    }

    companion object {
        val EMPTY = LyricsDoc(emptyList(), synced = false)

        /** Plain text split into lines; blank lines are kept as paragraph gaps. */
        fun plain(text: String): LyricsDoc = LyricsDoc(
            text.replace("\r\n", "\n").replace('\r', '\n').trim('\n').split('\n')
                .map { LyricLine(0, it.trimEnd()) },
            synced = false
        ).takeUnless { it.isEmpty } ?: EMPTY
    }
}

/** Three dots that fill up while the song has not started to sing, when that takes a while. */
fun LyricsDoc.withIntro(): LyricsDoc {
    val sung = lines.dropWhile { it.text.isBlank() }
    val start = sung.firstOrNull()?.timeMs ?: return this
    if (!synced || start < SHORTEST_INTRO_MS) return this
    val dots = List(DOTS) {
        LyricWord(it * 2, start * it / DOTS, start * (it + 1) / DOTS)
    }
    return copy(lines = listOf(LyricLine(0, INTRO, dots)) + sung)
}

private const val SHORTEST_INTRO_MS = 4_000L
private const val DOTS = 3
private const val INTRO = "\u25CF \u25CF \u25CF"

/** How exactly these lyrics follow the song: none, plain text, line times or word times. */
val LyricsDoc.detail: Int
    get() = when {
        isEmpty -> 0
        !synced -> 1
        lines.none { it.words.isNotEmpty() } -> 2
        else -> MOST_DETAIL
    }

/** The [LyricsDoc.detail] of word times. */
const val MOST_DETAIL = 3
