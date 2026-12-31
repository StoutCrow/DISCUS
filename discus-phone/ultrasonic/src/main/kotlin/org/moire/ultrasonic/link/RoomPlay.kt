/*
 * RoomPlay.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import org.json.JSONObject

/** What the PC says about a room: the song, and when its very start is heard. */
data class RoomPlay(
    val id: String,
    val seq: Long,
    val playing: Boolean,
    val song: HandoffSong?,
    /** By the clock of the PC. */
    val zeroAt: Double?,
    /** Where it is paused. */
    val positionMs: Long,
    val next: HandoffSong?
) {
    companion object {
        /** Null for what can't be used. */
        fun of(json: JSONObject): RoomPlay? {
            val id = json.optString("id").ifEmpty { null } ?: return null
            val zero = json.optDouble("zeroAtMs").takeIf { it.isFinite() }
            val song = json.optJSONObject("song")?.let(HandoffSong::from)
            val playing = json.optBoolean("playing") && song != null
            if (playing && zero == null) return null
            return RoomPlay(
                id = id,
                seq = json.optLong("seq"),
                playing = playing,
                song = song,
                zeroAt = zero,
                positionMs = json.optLong("positionMs").coerceAtLeast(0),
                next = json.optJSONObject("next")?.let(HandoffSong::from)
            )
        }
    }
}
