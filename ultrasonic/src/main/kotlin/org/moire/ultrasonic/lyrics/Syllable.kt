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

/**
 * How raised a letter of a held note is, from 0 to 1, at [progress] of the note: it goes up as
 * the voice reaches it, stays up while the note lasts and comes down with its end.
 */
fun heldLetter(index: Int, count: Int, progress: Float): Float {
    val reached = ((progress * count - index) / LETTERS_RISING).coerceIn(0f, 1f)
    val fading = ((1f - progress) / RELEASE).coerceIn(0f, 1f)
    return smooth(reached) * smooth(fading)
}

private fun smooth(x: Float) = x * x * (1 + 2 * (1 - x))

// So many letters are on their way up at a time.
private const val LETTERS_RISING = 1.5f

// The last part of the note, in which the letters settle.
private const val RELEASE = 0.18f
private const val LONG_NOTE_MS = 700L

/** Whether a voice still holds a note of this line at [positionMs]; only real word times tell. */
fun LyricLine.lingersAt(positionMs: Long): Boolean =
    words.lastOrNull()?.endMs?.let { positionMs < it } == true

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
