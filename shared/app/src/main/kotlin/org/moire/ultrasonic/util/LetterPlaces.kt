/*
 * LetterPlaces.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/** A first letter and where its names begin in a list. */
data class LetterPlace(val letter: String, val position: Int)

/** Finds the letters to jump to in a list of names that is in alphabetical order. */
object LetterPlaces {
    /** Shorter lists are quicker to scroll. */
    private const val FEWEST_NAMES = 30
    private const val FEWEST_LETTERS = 3
    const val OTHER = "#"

    /** [names] by position; null for a row that is no name. Empty when letters are no help. */
    fun of(names: List<String?>): List<LetterPlace> {
        if (names.count { it != null } < FEWEST_NAMES) return emptyList()
        // Servers sort "The Beatles" under B, so a letter is where most of its names are.
        val longest = LinkedHashMap<String, IntRange>()
        var start = 0
        while (start < names.size) {
            val letter = names[start]?.let(::letterOf)
            var end = start
            while (end + 1 < names.size && names[end + 1]?.let(::letterOf) == letter) end++
            val run = start..end
            if (letter != null && run.count() > (longest[letter]?.count() ?: 0)) {
                longest[letter] = run
            }
            start = end + 1
        }
        return longest.map { (letter, run) -> LetterPlace(letter, run.first) }
            .sortedBy { it.position }
            .takeIf { it.size >= FEWEST_LETTERS }.orEmpty()
    }

    private fun letterOf(name: String): String {
        val first = FormatUtil.stripAccents(name.trim().take(1)).uppercase()
        return first.takeIf { it.firstOrNull()?.isLetter() == true } ?: OTHER
    }
}
