/*
 * LinkMessage.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/** What Discus and Discus Desktop say to each other over the home network, one JSON text each. */
sealed interface LinkMessage {
    data class Pair(val device: String, val name: String, val secret: String) : LinkMessage
    data class Paired(val token: String) : LinkMessage
    data class PairRefused(val reason: String) : LinkMessage
    data class Hello(
        val device: String,
        val token: String,
        val rooms: Boolean = false,
        val remote: Boolean = false
    ) : LinkMessage

    /** A TV asks to pair: [commit] is the hash of the random bytes it shows afterwards. */
    data class PairAsk(val device: String, val name: String, val commit: String) : LinkMessage
    data class PairNonce(val nonce: String) : LinkMessage
    data class PairReveal(val nonce: String) : LinkMessage

    /** [t0] is this side's clock; the PC adds its own two (see rooms.md). */
    data class Clock(val t0: Double, val t1: Double = 0.0, val t2: Double = 0.0) : LinkMessage

    /** All there is to know about the room [id]. [zeroAtMs] is on the PC's clock. */
    data class RoomPlay(
        val id: String,
        val seq: Long,
        val playing: Boolean,
        val song: HandoffSong?,
        val zeroAtMs: Double?,
        val positionMs: Long = 0,
        val next: HandoffSong? = null,
        val nextZeroAtMs: Double? = null
    ) : LinkMessage

    data class RoomEnd(val id: String) : LinkMessage
    data class RoomState(val id: String, val seq: Long, val state: String, val offMs: Long) :
        LinkMessage

    data class RoomDo(val id: String, val action: String, val positionMs: Long? = null) :
        LinkMessage
    data class Welcome(val name: String, val remote: Boolean = false) : LinkMessage

    data class RemoteOpen(val id: String) : LinkMessage
    data class RemoteClose(val id: String) : LinkMessage
    data class RemoteOff(val id: String) : LinkMessage

    data class RemoteState(
        val id: String,
        val seq: Long,
        val kind: String,
        val song: HandoffSong? = null,
        val playing: Boolean = false,
        val opening: Boolean = false,
        val problem: Boolean = false,
        val positionMs: Long = 0,
        val durationMs: Long = 0,
        val speed: Double = 1.0,
        val volume: Int = 100,
        val shuffle: Boolean = false,
        val repeat: Repeat = Repeat.OFF,
        val index: Int = -1,
        val queue: String = "",
        val total: Int = 0,
        val cover: String? = null
    ) : LinkMessage

    data class RemoteList(
        val id: String,
        val from: Int = 0,
        val count: Int = MAX_REMOTE_SONGS
    ) : LinkMessage

    data class RemoteQueue(
        val id: String,
        val queue: String,
        val total: Int,
        val from: Int,
        val songs: List<HandoffSong>
    ) : LinkMessage

    data class RemoteCover(val id: String, val cover: String) : LinkMessage

    data class RemotePicture(
        val id: String,
        val cover: String,
        val mime: String? = null,
        val data: String? = null
    ) : LinkMessage

    data class RemoteDo(
        val id: String,
        val action: String,
        val positionMs: Long? = null,
        val level: Int? = null,
        val on: Boolean? = null,
        val mode: String? = null,
        val queue: String? = null,
        val index: Int? = null,
        val to: Int? = null
    ) : LinkMessage

    data class RemoteDone(
        val id: String,
        val ok: Boolean,
        val reason: String? = null
    ) : LinkMessage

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
        const val MAX_REMOTE_SONGS = 200

        const val SONG_NOT_FOUND = "song-not-found"
        const val BUSY = "busy"
        const val ERROR = "error"
        const val QUEUE_CHANGED = "queue-changed"
        const val NOTHING = "nothing"

        fun encode(message: LinkMessage): String = when (message) {
            is Pair -> json("pair").put("device", message.device).put("name", message.name)
                .put("secret", message.secret)

            is Paired -> json("paired").put("token", message.token)

            is PairRefused -> json("pair-refused").put("reason", message.reason)

            is Hello -> json("hello").put("device", message.device).put("token", message.token)
                .putOpt("rooms", VERSION.takeIf { message.rooms })
                .putOpt("remote", VERSION.takeIf { message.remote })

            is PairAsk, is PairNonce, is PairReveal, is Clock -> nearby(message)

            is RoomPlay, is RoomEnd, is RoomState, is RoomDo -> nearby(message)

            is Welcome -> json("welcome").put("name", message.name)
                .putOpt("remote", VERSION.takeIf { message.remote })

            is RemoteOpen, is RemoteClose, is RemoteOff, is RemoteState, is RemoteList,
            is RemoteQueue, is RemoteCover, is RemotePicture, is RemoteDo,
            is RemoteDone -> remote(message)

            is Handoff -> json("handoff").put("id", message.id).put("index", message.index)
                .put("positionMs", message.positionMs).put("playing", message.playing)
                .put("repeat", message.repeat.name.lowercase())
                .put("songs", JSONArray(message.songs.map { it.toJson() }))

            is Result -> json("handoff-result").put("id", message.id).put("ok", message.ok)
                .put("skipped", message.skipped).putOpt("reason", message.reason)

            is Cancel -> json("handoff-cancel").put("id", message.id)
        }.toString()

        /** Pairing a TV and playing in several rooms. */
        private fun nearby(message: LinkMessage): JSONObject = when (message) {
            is PairAsk -> json("pair-ask").put("id", "a").put("device", message.device)
                .put("name", message.name).put("commit", message.commit)

            is PairNonce -> json("pair-nonce").put("nonce", message.nonce)

            is PairReveal -> json("pair-reveal").put("id", "a").put("nonce", message.nonce)

            is Clock -> json("clock").put("id", "c").put("t0", message.t0)
                .put("t1", message.t1).put("t2", message.t2)

            is RoomPlay -> json("room-play").put("id", message.id).put("seq", message.seq)
                .put("playing", message.playing).putOpt("song", message.song?.toJson())
                .putOpt("zeroAtMs", message.zeroAtMs).put("positionMs", message.positionMs)
                .putOpt("next", message.next?.toJson())
                .putOpt("nextZeroAtMs", message.nextZeroAtMs)

            is RoomEnd -> json("room-end").put("id", message.id)

            is RoomState -> json("room-state").put("id", message.id).put("seq", message.seq)
                .put("state", message.state).put("offMs", message.offMs)

            is RoomDo -> json("room-do").put("id", message.id).put("action", message.action)
                .putOpt("positionMs", message.positionMs)

            else -> error("Not one of these: $message")
        }

        /** Remote control of a player (see remote.md). */
        private fun remote(message: LinkMessage): JSONObject = when (message) {
            is RemoteOpen -> json("remote-open").put("id", message.id)

            is RemoteClose -> json("remote-close").put("id", message.id)

            is RemoteOff -> json("remote-off").put("id", message.id)

            is RemoteState -> json("remote-state").put("id", message.id).put("seq", message.seq)
                .put("kind", message.kind).putOpt("song", message.song?.toJson())
                .put("playing", message.playing).put("opening", message.opening)
                .putOpt("problem", true.takeIf { message.problem })
                .put("positionMs", message.positionMs).put("durationMs", message.durationMs)
                .put("speed", message.speed).put("volume", message.volume)
                .put("shuffle", message.shuffle).put("repeat", message.repeat.name.lowercase())
                .put("index", message.index).put("queue", message.queue)
                .put("total", message.total).putOpt("cover", message.cover)

            is RemoteList -> json("remote-list").put("id", message.id).put("from", message.from)
                .put("count", message.count)

            is RemoteQueue -> json("remote-queue").put("id", message.id)
                .put("queue", message.queue).put("total", message.total).put("from", message.from)
                .put("songs", JSONArray(message.songs.map { it.toJson() }))

            is RemoteCover -> json("remote-cover").put("id", message.id)
                .put("cover", message.cover)

            is RemotePicture -> json("remote-picture").put("id", message.id)
                .put("cover", message.cover).putOpt("mime", message.mime)
                .putOpt("data", message.data)

            is RemoteDo -> json("remote-do").put("id", message.id).put("action", message.action)
                .putOpt("positionMs", message.positionMs).putOpt("level", message.level)
                .putOpt("on", message.on).putOpt("mode", message.mode)
                .putOpt("queue", message.queue).putOpt("index", message.index)
                .putOpt("to", message.to)

            is RemoteDone -> json("remote-done").put("id", message.id).put("ok", message.ok)
                .putOpt("reason", message.reason)

            else -> error("Not one of these: $message")
        }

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

            "hello" -> Hello(
                json.getString("device"),
                json.getString("token"),
                json.optInt("rooms") == VERSION,
                json.optInt("remote") == VERSION
            )

            "welcome" -> Welcome(json.optString("name"), json.optInt("remote") == VERSION)

            "handoff" -> handoff(json)

            "handoff-result" -> Result(
                json.getString("id"),
                json.getBoolean("ok"),
                json.optInt("skipped"),
                json.text("reason")
            )

            "handoff-cancel" -> Cancel(json.getString("id"))

            else -> readNearby(json) ?: readRemote(json)
        }

        private fun readNearby(json: JSONObject): LinkMessage? = when (json.optString("type")) {
            "pair-ask" -> PairAsk(
                json.getString("device"),
                json.getString("name"),
                json.getString("commit")
            )

            "pair-nonce" -> PairNonce(json.getString("nonce"))

            "pair-reveal" -> PairReveal(json.getString("nonce"))

            "clock" -> Clock(json.getDouble("t0"), json.getDouble("t1"), json.getDouble("t2"))

            "room-play" -> roomPlay(json)

            "room-end" -> RoomEnd(json.getString("id"))

            "room-do" -> RoomDo(
                json.getString("id"),
                json.getString("action"),
                if (json.has("positionMs") && !json.isNull("positionMs")) {
                    json.getLong("positionMs")
                } else {
                    null
                }
            )

            else -> null
        }

        private fun readRemote(json: JSONObject): LinkMessage? = when (json.optString("type")) {
            "remote-open" -> RemoteOpen(json.getString("id"))

            "remote-close" -> RemoteClose(json.getString("id"))

            "remote-off" -> RemoteOff(json.getString("id"))

            "remote-state" -> remoteState(json)

            "remote-list" -> RemoteList(
                json.getString("id"),
                json.optInt("from", 0).coerceAtLeast(0),
                json.optInt("count", MAX_REMOTE_SONGS).coerceIn(0, MAX_REMOTE_SONGS)
            )

            "remote-queue" -> remoteQueue(json)

            "remote-cover" -> RemoteCover(json.getString("id"), json.getString("cover"))

            "remote-picture" -> RemotePicture(
                json.getString("id"),
                json.getString("cover"),
                json.text("mime"),
                json.text("data")
            )

            "remote-do" -> remoteDo(json)

            "remote-done" -> RemoteDone(
                json.getString("id"),
                json.getBoolean("ok"),
                json.text("reason")
            )

            else -> null
        }

        private fun remoteState(json: JSONObject): RemoteState {
            val repeat = json.optString("repeat")
            return RemoteState(
                id = json.getString("id"),
                seq = json.getLong("seq"),
                kind = json.optString("kind"),
                song = json.optJSONObject("song")?.let(HandoffSong::from),
                playing = json.optBoolean("playing"),
                opening = json.optBoolean("opening"),
                problem = json.optBoolean("problem"),
                positionMs = json.optLong("positionMs").coerceAtLeast(0),
                durationMs = json.optLong("durationMs").coerceAtLeast(0),
                speed = json.optDouble("speed", 1.0).takeIf { it.isFinite() } ?: 1.0,
                volume = json.optInt("volume", 100).coerceIn(0, 100),
                shuffle = json.optBoolean("shuffle"),
                repeat = Repeat.entries.find { it.name.equals(repeat, true) } ?: Repeat.OFF,
                index = json.optInt("index", -1),
                queue = json.optString("queue"),
                total = json.optInt("total", 0).coerceAtLeast(0),
                cover = json.text("cover")
            )
        }

        private fun remoteQueue(json: JSONObject): RemoteQueue {
            val list = json.getJSONArray("songs")
            val songs = List(list.length()) { HandoffSong.from(list.getJSONObject(it)) }
            return RemoteQueue(
                id = json.getString("id"),
                queue = json.optString("queue"),
                total = json.optInt("total", songs.size).coerceAtLeast(0),
                from = json.optInt("from", 0).coerceAtLeast(0),
                songs = songs
            )
        }

        private fun remoteDo(json: JSONObject) = RemoteDo(
            id = json.getString("id"),
            action = json.getString("action"),
            positionMs = json.wholeLong("positionMs"),
            level = json.wholeInt("level"),
            on = if (json.has("on") && !json.isNull("on")) json.getBoolean("on") else null,
            mode = json.text("mode"),
            queue = json.text("queue"),
            index = json.wholeInt("index"),
            to = json.wholeInt("to")
        )

        private fun roomPlay(json: JSONObject) = RoomPlay(
            id = json.getString("id"),
            seq = json.getLong("seq"),
            playing = json.getBoolean("playing"),
            song = json.optJSONObject("song")?.let(HandoffSong::from),
            zeroAtMs = json.number("zeroAtMs"),
            positionMs = json.optLong("positionMs").coerceAtLeast(0),
            next = json.optJSONObject("next")?.let(HandoffSong::from),
            nextZeroAtMs = json.number("nextZeroAtMs")
        )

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

private fun JSONObject.number(key: String): Double? =
    if (isNull(key)) null else optDouble(key).takeIf { it.isFinite() }

private fun JSONObject.text(key: String): String? =
    if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }

private fun JSONObject.wholeLong(key: String): Long? =
    if (has(key) && !isNull(key)) optLong(key) else null

private fun JSONObject.wholeInt(key: String): Int? =
    if (has(key) && !isNull(key)) optInt(key) else null
