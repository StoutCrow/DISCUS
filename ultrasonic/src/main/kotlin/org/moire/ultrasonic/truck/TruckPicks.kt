/*
 * TruckPicks.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.truck

import org.json.JSONException
import org.json.JSONObject

/** A playlist or an album that was picked, or taken off, on a PC. */
data class TruckPick(
    val kind: String,
    val id: String,
    val name: String,
    val artist: String?,
    val addedAt: Long,
    val changedAt: Long,
    val removed: Boolean
) {
    val key get() = "$kind:$id"

    companion object {
        const val PLAYLIST = "playlist"
        const val ALBUM = "album"
    }
}

/** The picks-*.jsonl files of the truck list, as docs/truck-list.md of Discus Desktop has them. */
object TruckPicks {
    private const val TYPE = "discus-truck"
    private const val VERSION = 1

    fun isOne(file: String) =
        file.startsWith("picks-") && file.endsWith(".jsonl") && "sync-conflict" !in file

    /** The device and its picks; null when it is no such file, or one that was cut off. */
    fun read(text: String): Pair<String, List<TruckPick>>? {
        val lines = text.removePrefix("\uFEFF").lines().filter { it.isNotBlank() }
        val header = lines.firstOrNull()?.let(::parsed) ?: return null
        val isOurs = header.optString("type") == TYPE && header.optInt("version") == VERSION
        val whole = lines.drop(1).mapNotNull(::parsed)
        if (!isOurs || whole.size < header.optInt("count", Int.MAX_VALUE)) return null
        return header.optString("device") to whole.mapNotNull(::pick)
    }

    private fun parsed(line: String): JSONObject? = try {
        JSONObject(line)
    } catch (@Suppress("SwallowedException") e: JSONException) {
        null
    }

    private fun pick(json: JSONObject): TruckPick? {
        val kind = json.optString("kind")
        val id = json.optString("id")
        val isKnown = kind == TruckPick.PLAYLIST || kind == TruckPick.ALBUM
        if (!isKnown || id.isEmpty()) return null
        return TruckPick(
            kind,
            id,
            json.optString("name"),
            json.optString("artist").takeIf { it.isNotEmpty() },
            json.optLong("addedAt"),
            json.optLong("changedAt"),
            json.optBoolean("removed")
        )
    }

    /** What counts for each: the last change; at the same moment, the one that keeps it. */
    fun winners(files: Collection<Pair<String, List<TruckPick>>>): List<TruckPick> {
        val order = compareBy<Pair<String, TruckPick>>(
            { it.second.changedAt },
            { !it.second.removed },
            { it.first }
        )
        return files.flatMap { (device, picks) -> picks.map { device to it } }
            .groupBy { it.second.key }
            .map { (_, same) -> same.maxWith(order).second }
            .sortedBy { it.addedAt }
    }
}
