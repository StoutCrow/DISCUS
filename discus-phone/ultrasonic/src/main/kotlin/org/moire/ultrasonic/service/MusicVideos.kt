/*
 * MusicVideos.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.StringSetting
import timber.log.Timber

/** Source preference for playing a song's linked music video. */
enum class VideoSourceMode(val key: String) {
    LOCAL("local"),
    SERVER("server"),
    BOTH("both");

    companion object {
        fun fromKey(key: String?): VideoSourceMode =
            entries.firstOrNull { it.key == key } ?: BOTH
    }
}

/** Persistent link between a canonical song identity and local/server music video sources. */
data class MusicVideoLink(
    val songKey: String,
    val localUri: String? = null,
    val serverUrl: String? = null,
    val mode: VideoSourceMode = VideoSourceMode.BOTH,
    val title: String? = null
)

/** Resolved playable music video source. */
sealed interface PlayableVideo {
    val target: String

    data class Local(override val target: String) : PlayableVideo
    data class Server(override val target: String) : PlayableVideo
}

/**
 * Local-first music video registry backed by [StringSetting] JSON.
 *
 * Songs are keyed canonically using [UnifiedLibraryRepository]-style normalized metadata
 * (`artist|album|title`, or `artist|title` when album is absent) so local and server copies
 * of the same song share one music video link.
 */
class MusicVideos(
    private val readText: () -> String = { stored },
    private val writeText: (String) -> Unit = { stored = it }
) {
    @Synchronized
    fun list(): List<MusicVideoLink> = loadAll()

    @Synchronized
    fun get(songKey: String): MusicVideoLink? =
        loadAll().firstOrNull { it.songKey == songKey }

    @Synchronized
    fun get(track: Track): MusicVideoLink? = get(songKey(track))

    @Synchronized
    fun save(link: MusicVideoLink) {
        val current = loadAll().filterNot { it.songKey == link.songKey }.toMutableList()
        current.add(link)
        saveAll(current)
    }

    @Synchronized
    fun setLocalUri(
        track: Track,
        uri: String,
        mode: VideoSourceMode? = null
    ): MusicVideoLink {
        val key = songKey(track)
        val existing = get(key)
        val updated = MusicVideoLink(
            songKey = key,
            localUri = uri,
            serverUrl = existing?.serverUrl,
            mode = mode ?: existing?.mode ?: VideoSourceMode.BOTH,
            title = track.title ?: existing?.title
        )
        save(updated)
        return updated
    }

    @Synchronized
    fun setServerUrl(
        track: Track,
        url: String?,
        mode: VideoSourceMode? = null
    ): MusicVideoLink {
        val key = songKey(track)
        val existing = get(key)
        val updated = MusicVideoLink(
            songKey = key,
            localUri = existing?.localUri,
            serverUrl = url?.takeIf { it.isNotBlank() },
            mode = mode ?: existing?.mode ?: VideoSourceMode.BOTH,
            title = track.title ?: existing?.title
        )
        save(updated)
        return updated
    }

    @Synchronized
    fun setMode(track: Track, mode: VideoSourceMode): MusicVideoLink {
        val key = songKey(track)
        val existing = get(key)
        val updated = MusicVideoLink(
            songKey = key,
            localUri = existing?.localUri,
            serverUrl = existing?.serverUrl,
            mode = mode,
            title = track.title ?: existing?.title
        )
        save(updated)
        return updated
    }

    @Synchronized
    fun unlink(songKey: String) {
        val current = loadAll()
        val remaining = current.filterNot { it.songKey == songKey }
        if (remaining.size != current.size) {
            saveAll(remaining)
        }
    }

    @Synchronized
    fun unlink(track: Track) = unlink(songKey(track))

    /**
     * Resolves the playable video for [songKey].
     *
     * Local always plays first whenever [VideoSourceMode] includes local (`LOCAL` or `BOTH`)
     * and [localUri] is readable; only falls back to [serverUrl] when local is unavailable
     * or `mode == SERVER`.
     */
    fun resolvePlayable(
        songKey: String,
        canReachLocal: Boolean = true,
        canReachServer: Boolean = true
    ): PlayableVideo? {
        val link = get(songKey) ?: return null
        val local = link.localUri?.takeIf { it.isNotBlank() }
        val server = link.serverUrl?.takeIf { it.isNotBlank() }
        return when (link.mode) {
            VideoSourceMode.LOCAL ->
                if (canReachLocal && local != null) PlayableVideo.Local(local) else null
            VideoSourceMode.SERVER ->
                if (canReachServer && server != null) PlayableVideo.Server(server) else null
            VideoSourceMode.BOTH -> when {
                canReachLocal && local != null -> PlayableVideo.Local(local)
                canReachServer && server != null -> PlayableVideo.Server(server)
                else -> null
            }
        }
    }

    fun resolvePlayable(
        track: Track,
        canReachLocal: Boolean = true,
        canReachServer: Boolean = true
    ): PlayableVideo? = resolvePlayable(songKey(track), canReachLocal, canReachServer)

    private fun loadAll(): List<MusicVideoLink> {
        val raw = readText()
        if (raw.isBlank()) return emptyList()
        return try {
            val root = JSONObject(raw)
            val array = root.optJSONArray(KEY_VIDEOS) ?: return emptyList()
            buildList(array.length()) {
                for (i in 0 until array.length()) {
                    array.optJSONObject(i)?.let(::decode)?.let(::add)
                }
            }
        } catch (e: JSONException) {
            Timber.w(e, "Ignoring unreadable music_videos JSON")
            emptyList()
        }
    }

    private fun saveAll(links: List<MusicVideoLink>) {
        if (links.isEmpty()) {
            writeText("")
            return
        }
        val array = JSONArray()
        links.forEach { array.put(encode(it)) }
        writeText(JSONObject().put(KEY_VIDEOS, array).toString())
    }

    private fun encode(link: MusicVideoLink): JSONObject = JSONObject().apply {
        put(KEY_SONG_KEY, link.songKey)
        link.localUri?.takeIf { it.isNotBlank() }?.let { put(KEY_LOCAL_URI, it) }
        link.serverUrl?.takeIf { it.isNotBlank() }?.let { put(KEY_SERVER_URL, it) }
        put(KEY_MODE, link.mode.key)
        link.title?.takeIf { it.isNotBlank() }?.let { put(KEY_TITLE, it) }
    }

    private fun decode(json: JSONObject): MusicVideoLink? {
        val key = json.optString(KEY_SONG_KEY).takeIf { it.isNotBlank() } ?: return null
        return MusicVideoLink(
            songKey = key,
            localUri = json.optString(KEY_LOCAL_URI).takeIf { it.isNotBlank() },
            serverUrl = json.optString(KEY_SERVER_URL).takeIf { it.isNotBlank() },
            mode = VideoSourceMode.fromKey(json.optString(KEY_MODE)),
            title = json.optString(KEY_TITLE).takeIf { it.isNotBlank() }
        )
    }

    companion object {
        private var stored by StringSetting("music_videos", "")

        private const val KEY_VIDEOS = "videos"
        private const val KEY_SONG_KEY = "songKey"
        private const val KEY_LOCAL_URI = "localUri"
        private const val KEY_SERVER_URL = "serverUrl"
        private const val KEY_MODE = "mode"
        private const val KEY_TITLE = "title"

        /**
         * Canonical song identity shared across local and server copies of the same track:
         * normalized `artist|album|title`, or `artist|title` when album is empty.
         */
        fun songKey(track: Track): String {
            val title = sortKey(track.title)
            if (title.isEmpty()) return "id:${track.id}"
            val artist = sortKey(track.artist)
            val album = sortKey(track.album)
            return if (album.isNotEmpty()) {
                "$artist|$album|$title"
            } else {
                "$artist|$title"
            }
        }
    }
}
