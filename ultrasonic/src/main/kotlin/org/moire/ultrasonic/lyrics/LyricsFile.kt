/*
 * LyricsFile.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import java.util.Locale
import org.snakeyaml.engine.v2.api.Load
import org.snakeyaml.engine.v2.api.LoadSettings

/**
 * Turns a Lyricsfile (lrclib.net/lyricsfile, YAML with line and word times) into LRC text with
 * word stamps, which [LrcParser] reads back. Null when it holds no timed line.
 */
object LyricsFile {
    fun toLrc(yaml: String): String? {
        val root = Load(LoadSettings.builder().build()).loadFromString(yaml) as? Map<*, *>
        val lines = (root?.get("lines") as? List<*>).orEmpty()
            .mapNotNull { it as? Map<*, *> }
            .filter { it.millis("start_ms") != null }
        val text = lines.mapIndexed { i, line ->
            line.toLrcLine(lines.getOrNull(i + 1)?.millis("start_ms"))
        }
        return text.joinToString("\n").ifBlank { null }
    }

    private fun Map<*, *>.toLrcLine(nextStart: Long?): String {
        val start = "[${stamp(millis("start_ms")!!)}]"
        val words = (this["words"] as? List<*>).orEmpty().mapNotNull { it as? Map<*, *> }
        if (words.isEmpty() || words.any { it.millis("start_ms") == null }) return start + text()
        // A line that ends where the next one starts says nothing about its last note.
        val end = words.last().millis("end_ms")
            ?: millis("end_ms")?.takeIf { nextStart == null || it < nextStart }
        return start + words.joinToString("") {
            "<${stamp(it.millis("start_ms")!!)}>${it.text()}"
        } +
            end?.let { "<${stamp(it)}>" }.orEmpty()
    }

    private fun Map<*, *>.text() = this["text"]?.toString().orEmpty().replace('\n', ' ')

    private fun Map<*, *>.millis(key: String) = (this[key] as? Number)?.toLong()?.coerceAtLeast(0)

    private fun stamp(ms: Long) = String.format(
        Locale.ROOT,
        "%02d:%02d.%03d",
        ms / MS_PER_MINUTE,
        ms % MS_PER_MINUTE / MS_PER_SECOND,
        ms % MS_PER_SECOND
    )

    private const val MS_PER_SECOND = 1000L
    private const val MS_PER_MINUTE = 60_000L
}
