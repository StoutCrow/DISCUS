/*
 * RecentSearches.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

/** The searches that led somewhere, the newest first. Kept on this phone only. */
object RecentSearches {
    private const val MOST = 6
    private const val BREAK = "\n"

    private var stored by StringSetting("recent_searches", "")

    val all: List<String> get() = stored.split(BREAK).filter(String::isNotEmpty)

    fun add(query: String) {
        stored = with(all, query).joinToString(BREAK)
    }

    fun remove(query: String) {
        stored = (all - query).joinToString(BREAK)
    }

    fun clear() {
        stored = ""
    }

    /** [query] in front of [old]. What was typed on the way to it ("be", "beat") goes. */
    fun with(old: List<String>, query: String): List<String> {
        val new = query.replace(BREAK, " ").trim()
        if (new.isEmpty()) return old
        return (listOf(new) + old.filterNot { new.startsWith(it, ignoreCase = true) }).take(MOST)
    }
}
