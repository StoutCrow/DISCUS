/*
 * Practice.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import kotlin.math.pow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import org.moire.ultrasonic.lyrics.LyricsDoc

/**
 * Sing and practice: the vocals down, another key, and a part of the song over and over. Nothing
 * of it is saved: it lasts until it is closed, and then songs play as before.
 */
object Practice {
    /** Where a part of the song starts and ends. */
    data class Part(val fromMs: Long, val toMs: Long)

    /** [vocals] in percent of how loud they were, [key] in half tones. */
    data class State(
        val on: Boolean = false,
        val vocals: Int = ALL,
        val key: Int = 0,
        val part: Part? = null
    )

    const val ALL = 100
    const val MOST_KEYS = 6
    private const val HALF_TONES = 12f
    private const val SHORTEST_MS = 1_000L
    private const val LONGEST_MS = 300_000L
    private const val LEAD_IN_MS = 150L

    /** The jump back has to come before the player goes on to the next song. */
    private const val BEFORE_END_MS = 300L

    private val mutableState = MutableStateFlow(State())
    val state: StateFlow<State> = mutableState.asStateFlow()

    private val mutableSides = MutableStateFlow<Boolean?>(null)

    /** Whether the song has stereo to take the middle out of; null while that is not known. */
    val sides: StateFlow<Boolean?> = mutableSides.asStateFlow()

    val pitch: Float get() = 2f.pow(state.value.key / HALF_TONES)

    fun open() = mutableState.update { it.copy(on = true) }

    fun close() {
        mutableState.value = State()
    }

    fun setVocals(percent: Int) = mutableState.update { it.copy(vocals = percent) }

    fun moveKey(by: Int) =
        mutableState.update { it.copy(key = (it.key + by).coerceIn(-MOST_KEYS, MOST_KEYS)) }

    fun repeat(part: Part?) = mutableState.update { it.copy(part = part) }

    /** The part belongs to its song; vocals and key go on to the next one. */
    fun onSong() {
        mutableSides.value = null
        repeat(null)
    }

    internal fun heard(sides: Boolean) {
        mutableSides.value = sides
    }

    /**
     * The sung line at [atMs], or the next one when nothing is sung there: from just before it to
     * just before the line after it. Null when there is none.
     */
    fun lineAt(doc: LyricsDoc, atMs: Long, durationMs: Long): Part? {
        if (!doc.synced) return null
        val lines = doc.lines
        lines.forEachIndexed { i, line ->
            if (line.text.none(Char::isLetterOrDigit)) return@forEachIndexed
            // The line after it, not a second voice with the same time.
            val next = lines.drop(i + 1).firstOrNull { it.timeMs > line.timeMs }
            val end = next?.let { it.timeMs - LEAD_IN_MS } ?: durationMs
            if (end > atMs) return fit(line.timeMs - LEAD_IN_MS, end, durationMs)
        }
        return null
    }

    /** A part that lies in the song and is neither too short nor too long; null when it can't. */
    fun fit(fromMs: Long, toMs: Long, durationMs: Long): Part? {
        val last = if (durationMs > 0) durationMs - BEFORE_END_MS else Long.MAX_VALUE
        val from = fromMs.coerceAtLeast(0)
        val asked = minOf(toMs, last)
        if (asked <= from) return null
        val to = from + (asked - from).coerceIn(SHORTEST_MS, LONGEST_MS)
        return Part(from, to).takeIf { to <= last }
    }
}
