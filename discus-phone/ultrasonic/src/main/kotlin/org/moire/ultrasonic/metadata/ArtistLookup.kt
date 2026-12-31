/*
 * ArtistLookup.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import java.io.IOException
import java.net.HttpURLConnection.HTTP_FORBIDDEN
import java.net.HttpURLConnection.HTTP_NOT_FOUND
import java.net.HttpURLConnection.HTTP_UNAVAILABLE
import java.util.concurrent.ConcurrentHashMap
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONObject

/** An artist on MusicBrainz. [about] tells artists with the same name apart. */
data class ArtistMatch(val id: String, val name: String, val about: String)

/** [released] is a date, a year or empty. */
data class ArtistAlbum(val title: String, val released: String) {
    val year: String get() = released.take(YEAR_LENGTH)

    private companion object {
        const val YEAR_LENGTH = 4
    }
}

data class ArtistBio(val text: String, val url: String)

data class ArtistDetails(val artist: ArtistMatch, val albums: List<ArtistAlbum>)

internal fun JSONObject.text(key: String): String? =
    if (isNull(key)) null else optString(key).ifBlank { null }

internal fun JSONArray?.items(): List<JSONObject> =
    if (this == null) emptyList() else (0 until length()).mapNotNull(::optJSONObject)

/**
 * Looks artists up the way Discus Desktop does: MusicBrainz (who it is, albums), Wikipedia by way
 * of Wikidata (bio) and ListenBrainz (similar artists). Only the artist's name goes out, then the
 * public ids that came back for it. Every call blocks. Answers are kept until the app closes.
 */
class ArtistLookup(
    private val client: OkHttpClient,
    /** The name the app gives itself at a host. */
    private val userAgent: (String) -> String,
    private val limiter: RequestLimiter = RequestLimiter(),
    private val pause: (Long) -> Unit = { Thread.sleep(it) }
) {
    private val details = ConcurrentHashMap<String, ArtistDetails>()
    private val bios = ConcurrentHashMap<String, ArtistBio>()
    private val similar = ConcurrentHashMap<String, List<String>>()

    /**
     * The artist of this name with their albums and soundtracks. When several share the name, the
     * one with an album in [owned]. Null when MusicBrainz has none.
     */
    @Throws(IOException::class)
    fun artist(name: String, owned: List<String>): ArtistDetails? {
        val key = ArtistAlbums.key(name)
        details[key]?.let { return it }
        val mine = owned.mapTo(HashSet(), ArtistAlbums::titleKey)
        val found = sequenceOf(name.trim(), ArtistAlbums.firstArtist(name)).distinct()
            .map(::named).firstOrNull { it.isNotEmpty() }.orEmpty()
        var first: ArtistDetails? = null
        for (match in found.take(MOST_NAMESAKES)) {
            val one = ArtistDetails(match, albums(match.id))
            if (first == null) first = one
            if (mine.isEmpty() || one.albums.any { ArtistAlbums.titleKey(it.title) in mine }) {
                first = one
                break
            }
        }
        return first?.also { details[key] = it }
    }

    /** The start of the artist's English Wikipedia article; null when there is none. */
    @Throws(IOException::class)
    fun bio(artistId: String): ArtistBio? {
        bios[artistId]?.let { return it }
        val article = articleOn(wikidataOf(artistId), introOnly = true) ?: return null
        val start = article.text.lines().map(String::trim).filter(String::isNotEmpty)
            .take(PARAGRAPHS)
        return ArtistBio(start.joinToString("\n\n"), article.url).also { bios[artistId] = it }
    }

    /** The English Wikipedia article of what [wikidata], a link, is about. */
    internal fun articleOn(wikidata: String?, introOnly: Boolean): ArtistBio? {
        val title = titleOf(wikidata) ?: return null
        val url = "https://en.wikipedia.org/w/api.php".toHttpUrl().newBuilder()
            .addQueryParameter("action", "query").addQueryParameter("prop", "extracts")
            .addQueryParameter("explaintext", "1")
            .addQueryParameter("redirects", "1").addQueryParameter("titles", title)
            .addQueryParameter("format", "json").addQueryParameter("formatversion", "2")
        if (introOnly) url.addQueryParameter("exintro", "1")
        val pages = get(url.build())?.let(::JSONObject)?.optJSONObject("query")
            ?.optJSONArray("pages")
        val text = pages.items().firstNotNullOfOrNull { it.text("extract") } ?: return null
        val page = "https://en.wikipedia.org/wiki/".toHttpUrl().newBuilder()
            .addPathSegment(title.replace(' ', '_')).build()
        return ArtistBio(text, page.toString())
    }

    /** Artists played by the same people, closest first. */
    @Throws(IOException::class)
    fun similar(artistId: String): List<String> = similar[artistId] ?: run {
        val url = "https://labs.api.listenbrainz.org/similar-artists/json".toHttpUrl().newBuilder()
            .addQueryParameter("artist_mbids", artistId)
            .addQueryParameter("algorithm", SIMILAR_BY).build()
        val names = get(url)?.let(::JSONArray).items().mapNotNull { it.text("name") }
        names.distinct().take(MOST_SIMILAR).also { similar[artistId] = it }
    }

    /** ListenBrainz passes on MusicBrainz's links, and is not busy half the time. */
    private fun wikidataOf(artistId: String): String? {
        val links = "https://api.listenbrainz.org/1/metadata/artist/".toHttpUrl().newBuilder()
            .addQueryParameter("artist_mbids", artistId).build()
        return get(links)?.let(::JSONArray).items().firstOrNull()
            ?.optJSONObject("rels")?.text("wikidata")
    }

    private fun titleOf(wikidata: String?): String? {
        val id = WIKIDATA_ID.find(wikidata.orEmpty())?.value ?: return null
        val url = "https://www.wikidata.org/w/api.php".toHttpUrl().newBuilder()
            .addQueryParameter("action", "wbgetentities").addQueryParameter("ids", id)
            .addQueryParameter("props", "sitelinks").addQueryParameter("sitefilter", "enwiki")
            .addQueryParameter("format", "json").build()
        return get(url)?.let(::JSONObject)?.optJSONObject("entities")?.optJSONObject(id)
            ?.optJSONObject("sitelinks")?.optJSONObject("enwiki")?.text("title")
    }

    private fun named(name: String): List<ArtistMatch> {
        val key = ArtistAlbums.key(name)
        if (key.isEmpty()) return emptyList()
        val quoted = name.replace("\\", "\\\\").replace("\"", "\\\"")
        val url = MUSICBRAINZ.toHttpUrl().newBuilder().addPathSegment("artist")
            .addQueryParameter("query", "artist:\"$quoted\" OR alias:\"$quoted\"")
            .addQueryParameter("limit", "25").addQueryParameter("fmt", "json").build()
        val found = musicBrainz(url)?.optJSONArray("artists").items()
        val same = found.filter { ArtistAlbums.key(it.text("name").orEmpty()) == key }
        val alias = found.filter { artist ->
            artist.optJSONArray("aliases").items()
                .any { ArtistAlbums.key(it.text("name").orEmpty()) == key }
        }
        return (same + alias).distinct().mapNotNull { artist ->
            val id = artist.text("id") ?: return@mapNotNull null
            ArtistMatch(id, artist.text("name") ?: name, aboutOf(artist))
        }
    }

    private fun aboutOf(artist: JSONObject): String {
        val life = artist.optJSONObject("life-span")
        val begin = life?.text("begin")?.take(YEAR)
        val end = life?.text("end")?.take(YEAR)
        val years = begin?.let { if (end == null) it else "$it\u2013$end" }
        val area = artist.optJSONObject("area")?.text("name")
        return listOfNotNull(artist.text("disambiguation"), area, years).joinToString(" \u00B7 ")
    }

    private fun albums(artistId: String): List<ArtistAlbum> {
        val all = ArrayList<ArtistAlbum>()
        for (page in 0 until MOST_PAGES) {
            // "website-default" leaves out what only ever came out as a bootleg.
            val url = MUSICBRAINZ.toHttpUrl().newBuilder().addPathSegment("release-group")
                .addQueryParameter("artist", artistId).addQueryParameter("type", "album")
                .addQueryParameter("release-group-status", "website-default")
                .addQueryParameter("limit", "$PER_PAGE")
                .addQueryParameter("offset", "${page * PER_PAGE}")
                .addQueryParameter("fmt", "json").build()
            val groups = musicBrainz(url)?.optJSONArray("release-groups").items()
            groups.filter(::isStudio).mapNotNullTo(all) { group ->
                val title = group.text("title") ?: return@mapNotNullTo null
                ArtistAlbum(title, group.text("first-release-date").orEmpty())
            }
            if (groups.size < PER_PAGE) break
        }
        return all
    }

    /** Soundtracks count too, but not live albums, compilations or remixes. */
    private fun isStudio(group: JSONObject): Boolean {
        val kinds = group.optJSONArray("secondary-types") ?: return true
        return (0 until kinds.length()).all { kinds.optString(it) == "Soundtrack" }
    }

    /** It often says that it is busy: ask again, and wait longer each time. */
    internal fun musicBrainz(url: HttpUrl): JSONObject? {
        var wait = FIRST_WAIT_MS
        repeat(ATTEMPTS - 1) {
            limiter.acquire()
            try {
                return get(url)?.let(::JSONObject)
            } catch (_: BusyException) {
                pause(wait)
                wait *= 2
            }
        }
        limiter.acquire()
        return get(url)?.let(::JSONObject)
    }

    /** Null for "not found". */
    internal fun get(url: HttpUrl): String? = bytes(url.toString())?.decodeToString()

    /** Null for "not found". */
    internal fun bytes(from: String): ByteArray? {
        val url = from.toHttpUrl()
        val request = Request.Builder().url(url).header("User-Agent", userAgent(url.host)).build()
        return client.newCall(request).execute().use { answer ->
            when {
                answer.isSuccessful -> answer.body.bytes()
                answer.code == HTTP_NOT_FOUND -> null
                else -> throw failure(url.host, answer.code)
            }
        }
    }

    private fun failure(host: String, code: Int): IOException = when (code) {
        HTTP_UNAVAILABLE, HTTP_TOO_MANY -> BusyException("$host is busy")
        HTTP_FORBIDDEN -> RefusedException("$host refused")
        else -> IOException("$host answered $code")
    }

    /** The site does not serve this app: asking again changes nothing. */
    class RefusedException(message: String) : IOException(message)

    private class BusyException(message: String) : IOException(message)

    private companion object {
        const val MUSICBRAINZ = "https://musicbrainz.org/ws/2/"
        const val SIMILAR_BY = "session_based_days_7500_session_300_contribution_5_" +
            "threshold_10_limit_100_filter_True_skip_30"
        const val HTTP_TOO_MANY = 429
        const val ATTEMPTS = 4
        const val FIRST_WAIT_MS = 1_000L
        const val PER_PAGE = 100
        const val MOST_PAGES = 5
        const val MOST_NAMESAKES = 3
        const val MOST_SIMILAR = 20
        const val PARAGRAPHS = 2
        const val YEAR = 4
        val WIKIDATA_ID = Regex("""\bQ\d+$""")
    }
}
