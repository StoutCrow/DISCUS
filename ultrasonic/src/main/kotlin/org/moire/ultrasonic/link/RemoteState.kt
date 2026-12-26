/*
 * RemoteState.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import org.json.JSONException
import org.json.JSONObject

/** What a PC plays, as it said it; see Disctop's docs/remote.md. */
data class RemoteState(
    val seq: Long,
    val kind: Kind,
    val song: HandoffSong?,
    val playing: Boolean,
    val opening: Boolean,
    val positionMs: Long,
    val durationMs: Long,
    val speed: Float,
    val volume: Int,
    val shuffle: Boolean,
    val repeat: LinkMessage.Repeat,
    val index: Int,
    val queue: String,
    val total: Int,
    val cover: String?,
    val problem: Boolean
) {
    enum class Kind { SONG, RADIO, PODCAST, NOTHING }

    val canSeek get() = durationMs > 0 && kind != Kind.NOTHING

    /** Where it is [passedMs] after this was said. */
    fun positionAfter(passedMs: Long): Long {
        val moved = if (playing && !opening) (passedMs * speed).toLong() else 0
        val now = positionMs + moved
        return if (durationMs > 0) now.coerceAtMost(durationMs) else now
    }

    companion object {
        const val LOUDEST = 100

        fun of(json: JSONObject): RemoteState? = try {
            RemoteState(
                seq = json.getLong("seq"),
                kind = Kind.entries.find { it.name.equals(json.optString("kind"), true) }
                    ?: Kind.NOTHING,
                song = json.optJSONObject("song")?.let(HandoffSong::from),
                playing = json.optBoolean("playing"),
                opening = json.optBoolean("opening"),
                positionMs = json.optLong("positionMs").coerceAtLeast(0),
                durationMs = json.optLong("durationMs").coerceAtLeast(0),
                speed = json.optDouble("speed", 1.0).toFloat(),
                volume = json.optInt("volume").coerceIn(0, LOUDEST),
                shuffle = json.optBoolean("shuffle"),
                repeat = LinkMessage.Repeat.entries
                    .find { it.name.equals(json.optString("repeat"), true) }
                    ?: LinkMessage.Repeat.OFF,
                index = json.optInt("index", -1),
                queue = json.optString("queue"),
                total = json.optInt("total").coerceAtLeast(0),
                cover = json.optString("cover").ifEmpty { null },
                problem = json.optBoolean("problem")
            )
        } catch (@Suppress("SwallowedException") e: JSONException) {
            null
        }
    }
}
