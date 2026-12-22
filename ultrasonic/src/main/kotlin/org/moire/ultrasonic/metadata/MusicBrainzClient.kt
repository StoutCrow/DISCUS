/*
 * MusicBrainzClient.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import java.io.IOException
import java.util.concurrent.ConcurrentHashMap
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request

/**
 * Read-only MusicBrainz lookups. Every call is a blocking network request, so call it off the
 * main thread, and only when the user asks for it (never in the background).
 *
 * Results are cached in memory for the life of this object. Search results are only
 * candidates: nothing here changes a music file or the server.
 *
 * [contact] goes into the User-Agent MusicBrainz requires. It must be set to a real contact
 * before any live use; while it is still [CONTACT_PLACEHOLDER] every request is refused.
 */
class MusicBrainzClient(
    private val versionName: String,
    private val contact: String = CONTACT_PLACEHOLDER,
    private val http: OkHttpClient = OkHttpClient(),
    private val limiter: RequestLimiter = RequestLimiter(),
    private val baseUrl: String = "https://musicbrainz.org/ws/2/"
) {
    private val lookups = ConcurrentHashMap<String, RecordingInfo>()
    private val searches = ConcurrentHashMap<String, List<RecordingInfo>>()

    val userAgent: String get() = "Discus/$versionName ( $contact )"

    /** False until a real contact replaces [CONTACT_PLACEHOLDER]; no request is made before. */
    val isContactSet: Boolean get() = contact != CONTACT_PLACEHOLDER

    /** Finds the song by its MusicBrainz track id when known, else searches (max 5 hits). */
    fun find(query: SongQuery): Result<List<RecordingInfo>> = runCatching {
        val id = query.musicBrainzTrackId
        if (!id.isNullOrBlank()) listOf(lookup(id)) else search(query)
    }

    fun lookup(recordingId: String): RecordingInfo = lookups.getOrPut(recordingId) {
        MusicBrainzParser.parseRecording(get(lookupUrl(recordingId)))
    }

    fun search(query: SongQuery): List<RecordingInfo> {
        val url = searchUrl(query) ?: return emptyList()
        return searches.getOrPut(url.toString()) { MusicBrainzParser.parseSearch(get(url)) }
    }

    fun lookupUrl(recordingId: String): HttpUrl = baseUrl.toHttpUrl().newBuilder()
        .addPathSegment("recording")
        .addPathSegment(recordingId)
        .addQueryParameter("inc", LOOKUP_INC)
        .addQueryParameter("fmt", "json")
        .build()

    /** Null when there is nothing to search for. */
    fun searchUrl(query: SongQuery): HttpUrl? {
        val terms = listOf(
            "recording" to query.title,
            "artist" to query.artist,
            "release" to query.album
        )
            .filter { !it.second.isNullOrBlank() }
            .joinToString(" AND ") { (field, value) -> "$field:\"${escape(value!!)}\"" }
        if (terms.isEmpty()) return null
        return baseUrl.toHttpUrl().newBuilder()
            .addPathSegment("recording")
            .addQueryParameter("query", terms)
            .addQueryParameter("limit", MAX_CANDIDATES.toString())
            .addQueryParameter("fmt", "json")
            .build()
    }

    private fun get(url: HttpUrl): String {
        check(contact != CONTACT_PLACEHOLDER) {
            "MusicBrainz contact not set; live requests refused"
        }
        limiter.acquire()
        val request = Request.Builder().url(url).header("User-Agent", userAgent).build()
        http.newCall(request).execute().use { response ->
            if (!response.isSuccessful) throw IOException("MusicBrainz answered ${response.code}")
            return response.body.string()
        }
    }

    private fun escape(value: String) = value.replace("\\", "\\\\").replace("\"", "\\\"")

    companion object {
        /** Oliver must replace this with a real contact before any live use. */
        const val CONTACT_PLACEHOLDER = "contact-placeholder"
        const val MAX_CANDIDATES = 5
        private const val LOOKUP_INC =
            "artist-credits+releases+release-groups+artist-rels+work-rels+work-level-rels"
    }
}
