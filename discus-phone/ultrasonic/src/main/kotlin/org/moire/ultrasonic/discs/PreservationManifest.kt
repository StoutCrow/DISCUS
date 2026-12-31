/*
 * PreservationManifest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import org.json.JSONArray
import org.json.JSONObject

/** Builds `credits.json` and `.cue` preservation summaries for a physical disc. */
object PreservationManifest {
    private val TRACK_DURATION = Regex("""\((\d+):(\d{2})\)\s*$""")

    fun creditsJson(disc: Disc, detail: DiscDetail?): String {
        val root = JSONObject()
            .put("format", disc.format.word)
            .put("artist", disc.artist)
            .put("album", disc.album)
        disc.year?.let { root.put("year", it) }
        disc.barcode?.takeIf { it.isNotBlank() }?.let { root.put("barcode", it) }
        disc.releaseId?.takeIf { it.isNotBlank() }?.let { root.put("releaseId", it) }
        detail?.label?.takeIf { it.isNotBlank() }?.let { root.put("label", it) }
        (detail?.catalog ?: disc.releaseId)?.takeIf {
            it.isNotBlank()
        }?.let { root.put("catalog", it) }
        detail?.let { root.put("count", it.count) }

        val credits = JSONObject()
        detail?.producer?.takeIf { it.isNotBlank() }?.let { credits.put("producer", it) }
        detail?.mastering?.takeIf { it.isNotBlank() }?.let { credits.put("mastering", it) }
        detail?.mixing?.takeIf { it.isNotBlank() }?.let { credits.put("mixing", it) }
        detail?.artwork?.takeIf { it.isNotBlank() }?.let { credits.put("artwork", it) }
        detail?.photographer?.takeIf { it.isNotBlank() }?.let { credits.put("photographer", it) }
        detail?.studio?.takeIf { it.isNotBlank() }?.let { credits.put("studio", it) }
        detail?.pressingPlant?.takeIf { it.isNotBlank() }?.let { credits.put("pressingPlant", it) }
        detail?.matrixRunout?.takeIf { it.isNotBlank() }?.let { credits.put("matrixRunout", it) }
        if (credits.length() > 0) root.put("credits", credits)

        val tracks = detail?.tracks.orEmpty()
        if (tracks.isNotEmpty()) {
            root.put("tracks", JSONArray(tracks))
        }

        val details = detail?.details.orEmpty()
        if (details.isNotEmpty()) {
            val detailsObj = JSONObject()
            details.forEach { (key, value) -> detailsObj.put(key.word, value) }
            root.put("details", detailsObj)
        }
        return root.toString(2)
    }

    fun cueSummary(disc: Disc, detail: DiscDetail?): String {
        val lines = mutableListOf<String>()
        lines += "REM FORMAT ${disc.format.word.uppercase()}"
        disc.year?.let { lines += "REM DATE $it" }
        detail?.label?.takeIf { it.isNotBlank() }?.let { lines += "REM LABEL ${cueValue(it)}" }
        (detail?.catalog ?: disc.releaseId)?.takeIf { it.isNotBlank() }?.let {
            lines += "REM CATALOG ${cueValue(it)}"
        }
        detail?.producer?.takeIf {
            it.isNotBlank()
        }?.let { lines += "REM PRODUCER ${cueValue(it)}" }
        detail?.mastering?.takeIf { it.isNotBlank() }?.let {
            lines += "REM MASTERING ${cueValue(it)}"
        }
        detail?.studio?.takeIf { it.isNotBlank() }?.let { lines += "REM STUDIO ${cueValue(it)}" }
        detail?.pressingPlant?.takeIf { it.isNotBlank() }?.let {
            lines += "REM PRESSING_PLANT ${cueValue(it)}"
        }
        detail?.matrixRunout?.takeIf { it.isNotBlank() }?.let {
            lines += "REM MATRIX_RUNOUT ${cueValue(it)}"
        }
        lines += "PERFORMER \"${cueQuote(disc.artist)}\""
        lines += "TITLE \"${cueQuote(disc.album)}\""
        val fileBase = "${disc.artist} - ${disc.album}"
            .replace(Regex("""[\\/:*?"<>|]"""), "_")
            .trim()
            .ifEmpty { "disc" }
        lines += "FILE \"$fileBase.flac\" WAVE"

        var totalSeconds = 0
        detail?.tracks.orEmpty().forEachIndexed { index, raw ->
            val trackNum = (index + 1).toString().padStart(2, '0')
            val match = TRACK_DURATION.find(raw)
            val title = if (match != null) raw.removeRange(match.range).trim() else raw.trim()
            val mm = (totalSeconds / 60).toString().padStart(2, '0')
            val ss = (totalSeconds % 60).toString().padStart(2, '0')
            lines += "  TRACK $trackNum AUDIO"
            lines += "    TITLE \"${cueQuote(title)}\""
            lines += "    INDEX 01 $mm:$ss:00"
            if (match != null) {
                val mins = match.groupValues[1].toIntOrNull() ?: 0
                val secs = match.groupValues[2].toIntOrNull() ?: 0
                totalSeconds += mins * 60 + secs
            }
        }
        return lines.joinToString("\n")
    }

    fun shareText(disc: Disc, detail: DiscDetail?): String = buildString {
        append("=== credits.json ===\n")
        append(creditsJson(disc, detail))
        append("\n\n=== preservation.cue ===\n")
        append(cueSummary(disc, detail))
    }

    private fun cueQuote(value: String) = value.replace("\"", "'").replace("\n", " ").trim()

    private fun cueValue(value: String) = value.replace("\n", " ").trim()
}
