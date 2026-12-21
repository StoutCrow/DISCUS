/*
 * QueryDedupe.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/**
 * Remembers the last query whose answer arrived, so typing "ab", "abc" and back to "ab" asks
 * for "ab" once. Case and surrounding spaces don't make a different query.
 */
class QueryDedupe {
    @Volatile
    private var answered: String? = null

    private fun normal(query: String) = query.trim().lowercase()

    fun isAnswered(query: String) = answered == normal(query)

    fun markAnswered(query: String) {
        answered = normal(query)
    }

    fun reset() {
        answered = null
    }
}
