/*
 * LrcLib.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import java.io.IOException
import java.net.HttpURLConnection.HTTP_NOT_FOUND
import java.net.HttpURLConnection.HTTP_UNAVAILABLE
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import org.json.JSONObject
import org.moire.ultrasonic.domain.Track

/**
 * Looks one song up on lrclib.net, a free lyrics database. Sends the song's title, artist,
 * album and length, and nothing about the user or the server.
 */
class LrcLib(
    private val client: OkHttpClient,
    private val userAgent: String,
    private val now: () -> Long = System::currentTimeMillis
) {
    // Set when the site asks for a pause (Retry-After); nothing is sent before it.
    @Volatile
    private var pausedUntil = 0L

    /** LRC or plain text of the best match, or null when the site has none for this song. */
    @Throws(IOException::class)
    fun find(track: Track): String? {
        val title = track.title
        val artist = track.artist
        if (title.isNullOrBlank() || artist.isNullOrBlank()) return null
        if (now() < pausedUntil) throw IOException("lrclib.net asked for a pause")
        val url = "https://lrclib.net/api/get".toHttpUrl().newBuilder()
            .addQueryParameter("track_name", title)
            .addQueryParameter("artist_name", artist)
        track.album?.takeIf { it.isNotBlank() }?.let { url.addQueryParameter("album_name", it) }
        track.duration?.takeIf { it in 1..MAX_SECONDS }
            ?.let { url.addQueryParameter("duration", "$it") }
        val request = Request.Builder().url(url.build()).header("User-Agent", userAgent).build()
        return client.newCall(request).execute().use(::read)
    }

    private fun read(response: Response): String? {
        if (response.code == HTTP_NOT_FOUND) return null
        if (response.code == HTTP_TOO_MANY || response.code == HTTP_UNAVAILABLE) {
            val seconds = response.header("Retry-After")?.toLongOrNull() ?: DEFAULT_PAUSE_S
            pausedUntil = now() + seconds * MS_PER_SECOND
        }
        if (!response.isSuccessful) throw IOException("lrclib.net answered ${response.code}")
        val json = JSONObject(response.body.string())
        val words = if (json.optBoolean("hasWordSync")) {
            // The format is a draft: one that can't be read still leaves the line times.
            runCatching { LyricsFile.toLrc(json.text("lyricsfile").orEmpty()) }.getOrNull()
        } else {
            null
        }
        return words ?: json.text("syncedLyrics") ?: json.text("plainLyrics")
    }

    private fun JSONObject.text(key: String) =
        if (isNull(key)) null else optString(key).ifBlank { null }

    private companion object {
        const val HTTP_TOO_MANY = 429
        const val MAX_SECONDS = 3600
        const val DEFAULT_PAUSE_S = 60L
        const val MS_PER_SECOND = 1000L
    }
}
