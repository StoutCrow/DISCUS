/*
 * LinkMessage.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import android.os.SystemClock
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/** What Discus and Discus Desktop say to each other over the home network, one JSON text each. */
sealed interface LinkMessage {
    data class Pair(val device: String, val name: String, val secret: String) : LinkMessage
    data class Paired(val token: String) : LinkMessage
    data class PairRefused(val reason: String) : LinkMessage
    data class Hello(val device: String, val token: String) : LinkMessage

    /** [remote] when it can be controlled from here, if its user allows it. */
    data class Welcome(val name: String, val remote: Boolean = false) : LinkMessage

    /** One of the messages of Disctop's docs/remote.md, as it is; [RemoteState] reads them. */
    data class Remote(val json: JSONObject) : LinkMessage {
        val type: String get() = json.optString("type")
    }

    /** One of the messages of Disctop's docs/rooms.md, and when it came by the phone's clock. */
    data class Room(val json: JSONObject, val heardAt: Double = clock()) : LinkMessage

    /** A queue in the order it plays, to go on with at [index] and [positionMs]. */
    data class Handoff(
        val id: String,
        val songs: List<HandoffSong>,
        val index: Int,
        val positionMs: Long,
        val playing: Boolean,
        val repeat: Repeat
    ) : LinkMessage

    data class Result(
        val id: String,
        val ok: Boolean,
        val skipped: Int = 0,
        val reason: String? = null
    ) : LinkMessage

    data class Cancel(val id: String) : LinkMessage

    enum class Repeat { OFF, ALL, ONE }

    companion object {
        const val VERSION = 1

        /** Longer texts are not read. */
        const val MAX_LENGTH = 1024 * 1024
        const val MAX_SONGS = 1000

        const val SONG_NOT_FOUND = "song-not-found"
        const val BUSY = "busy"
        const val ERROR = "error"

        private const val NANOS = 1_000_000.0

        /** In milliseconds; it only goes forward. */
        fun clock() = SystemClock.elapsedRealtimeNanos() / NANOS

        fun encode(message: LinkMessage): String = when (message) {
            is Pair -> json("pair").put("device", message.device).put("name", message.name)
                .put("secret", message.secret)

            is Paired -> json("paired").put("token", message.token)

            is PairRefused -> json("pair-refused").put("reason", message.reason)

            is Hello -> json("hello").put("device", message.device).put("token", message.token)
                // It can play along with the PC.
                .put("rooms", 1)

            is Welcome -> json("welcome").put("name", message.name)
                .apply { if (message.remote) put("remote", 1) }

            is Remote -> message.json.put("v", VERSION)

            is Room -> message.json.put("v", VERSION)

            is Handoff -> json("handoff").put("id", message.id).put("index", message.index)
                .put("positionMs", message.positionMs).put("playing", message.playing)
                .put("repeat", message.repeat.name.lowercase())
                .put("songs", JSONArray(message.songs.map { it.toJson() }))

            is Result -> json("handoff-result").put("id", message.id).put("ok", message.ok)
                .put("skipped", message.skipped).putOpt("reason", message.reason)

            is Cancel -> json("handoff-cancel").put("id", message.id)
        }.toString()

        /** Null for what this version doesn't know or can't use. */
        fun decode(text: String): LinkMessage? {
            if (text.length > MAX_LENGTH) return null
            return try {
                read(JSONObject(text))
            } catch (@Suppress("SwallowedException") e: JSONException) {
                null
            }
        }

        private fun json(type: String) = JSONObject().put("type", type).put("v", VERSION)

        private fun read(json: JSONObject): LinkMessage? = when (json.optString("type")) {
            "pair" ->
                Pair(json.getString("device"), json.getString("name"), json.getString("secret"))

            "paired" -> Paired(json.getString("token")).takeIf { it.token.isNotEmpty() }

            "pair-refused" -> PairRefused(json.optString("reason"))

            "hello" -> Hello(json.getString("device"), json.getString("token"))

            "welcome" -> Welcome(json.optString("name"), json.optInt("remote") >= 1)

            "handoff" -> handoff(json)

            "handoff-result" -> Result(
                json.getString("id"),
                json.getBoolean("ok"),
                json.optInt("skipped"),
                json.text("reason")
            )

            "handoff-cancel" -> Cancel(json.getString("id"))

            "clock", "room-play", "room-end" -> Room(json)

            else -> Remote(json).takeIf { it.type.startsWith("remote-") }
        }

        private fun handoff(json: JSONObject): Handoff? {
            val list = json.getJSONArray("songs")
            val songs = List(list.length()) { HandoffSong.from(list.getJSONObject(it)) }
            val index = json.getInt("index")
            if (songs.size > MAX_SONGS || index !in songs.indices) return null
            val repeat = json.optString("repeat")
            return Handoff(
                id = json.getString("id"),
                songs = songs,
                index = index,
                positionMs = json.optLong("positionMs").coerceAtLeast(0),
                playing = json.optBoolean("playing"),
                repeat = Repeat.entries.find { it.name.equals(repeat, true) } ?: Repeat.OFF
            )
        }
    }
}

/** [trackId] is the music server's; null for a song that only the sender has as a file. */
data class HandoffSong(
    val trackId: String?,
    val mbid: String?,
    val title: String,
    val artist: String?,
    val album: String?,
    val durationSec: Int?
) {
    fun toJson(): JSONObject = JSONObject().putOpt("trackId", trackId).putOpt("mbid", mbid)
        .put("title", title).putOpt("artist", artist).putOpt("album", album)
        .putOpt("durationSec", durationSec)

    companion object {
        fun from(json: JSONObject) = HandoffSong(
            json.text("trackId"),
            json.text("mbid"),
            json.optString("title"),
            json.text("artist"),
            json.text("album"),
            json.optInt("durationSec").takeIf { it > 0 }
        )
    }
}

private fun JSONObject.text(key: String): String? =
    if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }
