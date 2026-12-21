/*
 * StructuredLyricsConverter.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import org.moire.ultrasonic.api.subsonic.models.StructuredLyrics

/**
 * Picks the best document of a getLyricsBySongId answer: a synced one if there is one,
 * else the first; unsynced lines are the fallback. The API's offset (positive = sooner)
 * is applied to the line times.
 */
fun List<StructuredLyrics>.toLyricsDoc(): LyricsDoc? {
    val chosen = firstOrNull { it.synced && it.line.any { l -> l.start != null } }
        ?: firstOrNull()
        ?: return null
    val synced = chosen.synced && chosen.line.all { it.start != null }
    val lines = chosen.line.map {
        LyricLine(
            if (synced) (it.start!! - chosen.offset).coerceAtLeast(0) else 0,
            it.value
        )
    }
    val doc = LyricsDoc(if (synced) lines.sortedBy { it.timeMs } else lines, synced)
    return doc.takeUnless { it.isEmpty }
}
