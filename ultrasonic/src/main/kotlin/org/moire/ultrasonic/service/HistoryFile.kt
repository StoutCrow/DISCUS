/*
 * HistoryFile.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.data.trackKey

/**
 * One device's listening history as Discus and Discus Desktop share it (docs/shared-history.md):
 * a line that says whose it is, then a line for each play. Only that device writes the file.
 */
class HistoryFile(val device: String, val name: String, val plays: List<PlayRow>) {
    companion object {
        const val VERSION = 1
        private const val TYPE = "discus-history"

        /** Marks the plays of other devices; no server has this id. */
        const val OTHER_DEVICE = -2

        /** Marks the plays that a backup brought back. */
        const val RESTORED = -3

        /** Whether the song of [play] has to be found by its name. */
        fun isNamed(play: PlayRow) = play.serverId == OTHER_DEVICE || play.serverId == RESTORED

        fun nameOf(device: String) = "history-$device.jsonl"

        fun isHistory(file: String) = file.startsWith("history-") && file.endsWith(".jsonl") &&
            "sync-conflict" !in file

        fun header(device: String, name: String) = JSONObject()
            .put("type", TYPE).put("version", VERSION).put("device", device).put("name", name)
            .toString() + "\n"

        fun line(play: PlayRow) = JSONObject()
            .put("startedAt", play.startedAt)
            .put("playedMs", play.playedMs)
            .putOpt("title", play.title)
            .putOpt("artist", play.artist)
            .putOpt("album", play.album)
            .putOpt("durationSec", play.durationSec)
            .putOpt("trackId", play.trackId.takeUnless { isSdTrackId(it) || isMadeUp(play) })
            .toString() + "\n"

        /** The id of a play that came without one, see [play]. */
        private fun isMadeUp(play: PlayRow) =
            isNamed(play) && play.trackId.endsWith("@${play.startedAt}")

        /** Null when it isn't a history this version can read. Lines that make no sense are left out. */
        fun parse(text: String): HistoryFile? {
            val lines = text.lineSequence().iterator()
            val header = if (lines.hasNext()) parsed(lines.next()) else null
            val device = header?.optString("device").orEmpty()
            if (header?.optString("type") != TYPE || device.isEmpty()) return null
            if (header.optInt("version", VERSION) > VERSION) return null
            // The same start again is the same play that went on: the last line counts.
            val plays = LinkedHashMap<Long, PlayRow>()
            lines.forEach { line ->
                parsed(line)?.let { play(device, it) }?.let { plays[it.startedAt] = it }
            }
            return HistoryFile(device, header.optString("name"), plays.values.toList())
        }

        private fun parsed(line: String): JSONObject? = try {
            JSONObject(line)
        } catch (@Suppress("SwallowedException") e: JSONException) {
            // Perhaps the last line, which is still on its way.
            null
        }

        private fun play(device: String, json: JSONObject): PlayRow? {
            val startedAt = json.optLong("startedAt")
            val title = json.text("title")
            if (startedAt <= 0 || title == null) return null
            val row = PlayRow(
                startedAt = startedAt,
                trackKey = "",
                trackId = json.text("trackId") ?: "$device@$startedAt",
                serverId = OTHER_DEVICE,
                title = title,
                artist = json.text("artist"),
                artistId = null,
                album = json.text("album"),
                albumId = null,
                parent = null,
                coverArt = null,
                path = null,
                suffix = null,
                durationSec = json.optInt("durationSec").takeIf { it > 0 },
                playedMs = json.optLong("playedMs").coerceAtLeast(0)
            )
            return row.copy(trackKey = trackKey(row.toTrack()))
        }

        private fun JSONObject.text(key: String) =
            if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }
    }
}
