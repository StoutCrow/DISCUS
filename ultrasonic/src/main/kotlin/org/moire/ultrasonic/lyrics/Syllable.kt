/*
 * Syllable.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

/** The characters [start] until [end] of a line, sung from [startMs] to [endMs]. */
data class Syllable(val start: Int, val end: Int, val startMs: Long, val endMs: Long) {
    /** A note held long enough to deserve its own animation. */
    val isLong: Boolean get() = endMs - startMs >= LONG_NOTE_MS

    /** How far it is sung at [positionMs], from 0 to 1. */
    fun progress(positionMs: Long): Float = when {
        positionMs >= endMs -> 1f
        positionMs <= startMs -> 0f
        else -> (positionMs - startMs).toFloat() / (endMs - startMs)
    }
}

private const val LONG_NOTE_MS = 900L

/**
 * The whole line cut into the pieces that light up one after the other. Real word times are
 * used when the line has them. Otherwise the pieces are its words, paced like [sungFraction]:
 * those estimates are never long notes, because nothing says the singer holds them.
 */
fun LyricLine.syllables(nextStartMs: Long?): List<Syllable> =
    if (words.isEmpty()) estimated(nextStartMs) else timed(nextStartMs)

private fun LyricLine.timed(nextStartMs: Long?): List<Syllable> {
    val first = words.first()
    val lead = Syllable(0, first.charIndex, minOf(timeMs, first.timeMs), first.timeMs)
    val rest = words.mapIndexed { i, word ->
        val next = words.getOrNull(i + 1)
        val end = next?.charIndex ?: text.length
        val cap = word.timeMs + (end - word.charIndex) * MAX_MS_PER_CHAR
        val endMs = word.endMs ?: next?.timeMs ?: minOf(nextStartMs ?: Long.MAX_VALUE, cap)
        Syllable(word.charIndex, end, word.timeMs, maxOf(endMs, word.timeMs))
    }
    return (listOf(lead) + rest).filter { it.end > it.start }
}

private fun LyricLine.estimated(nextStartMs: Long?): List<Syllable> {
    if (text.isEmpty()) return emptyList()
    val cap = timeMs + text.length * MAX_MS_PER_CHAR
    val span = (minOf(nextStartMs ?: Long.MAX_VALUE, cap) - timeMs).coerceAtLeast(0)
    fun at(index: Int) = timeMs + span * index / text.length
    // Each piece is a word with the spaces after it, so no character is left out.
    val starts = listOf(0) + (1 until text.length).filter {
        text[it - 1].isWhitespace() && !text[it].isWhitespace()
    }
    return starts.mapIndexed { i, start ->
        val end = starts.getOrNull(i + 1) ?: text.length
        Syllable(start, end, at(start), at(end))
    }
}
