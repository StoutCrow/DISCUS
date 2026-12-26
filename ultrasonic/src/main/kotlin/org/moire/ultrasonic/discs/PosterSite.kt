/*
 * PosterSite.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.IOException
import java.net.HttpURLConnection.HTTP_FORBIDDEN
import java.net.HttpURLConnection.HTTP_UNAUTHORIZED
import kotlin.math.abs
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONException
import org.json.JSONObject

/** TMDB does not take the token. */
class TokenRefusedException : IOException("The token was refused")

/**
 * Finds posters on TMDB with the user's own API Read Access Token, by the rules of
 * docs/owned-discs.md in Discus Desktop. Only titles and years are sent, and the token only goes
 * in a header. Everything here blocks.
 */
class PosterSite(
    private val client: OkHttpClient,
    private val userAgent: String,
    private val api: HttpUrl = "https://api.themoviedb.org/3/".toHttpUrl(),
    private val pictures: HttpUrl = "https://image.tmdb.org/t/p/w342/".toHttpUrl()
) {
    private class Found(val path: String, val year: Int?)

    /** Throws when TMDB does not take the [token]. */
    @Throws(IOException::class)
    fun check(token: String) {
        ask(address("configuration"), token)
    }

    private fun address(path: String) = api.newBuilder().addPathSegments(path).build()

    /** The path of the poster, or null when there is none that is surely this one's. */
    @Throws(IOException::class)
    fun find(title: Title, token: String): String? {
        val name = if (title.isTv) showOf(title.name) else title.name
        val search = address(if (title.isTv) "search/tv" else "search/movie").newBuilder()
            .addQueryParameter("include_adult", "false").addQueryParameter("query", name).build()
        if (!title.isTv && title.year != null) {
            val dated = search.newBuilder().addQueryParameter("year", "${title.year}").build()
            pick(ask(dated, token), name, title)?.let { return it }
        }
        return pick(ask(search, token), name, title)
    }

    private fun pick(answer: JSONObject, name: String, title: Title): String? {
        val wanted = normed(name)
        val date = if (title.isTv) "first_air_date" else "release_date"
        val results = answer.optJSONArray("results") ?: throw IOException("Not understood")
        // A wrong poster is worse than none, so the name has to be the same.
        val same = (0 until results.length()).mapNotNull(results::optJSONObject)
            .filter { found -> NAMES.any { key -> found.words(key)?.let(::normed) == wanted } }
            .mapNotNull { found ->
                found.words("poster_path")?.takeIf(PATH::matches)
                    ?.let { Found(it, found.words(date)?.take(YEAR_LENGTH)?.toIntOrNull()) }
            }
        val about = title.year ?: return same.firstOrNull()?.path
        if (title.isTv) {
            // The newest show that had begun by then.
            return same.filter { it.year == null || it.year <= about }
                .maxByOrNull { it.year ?: 0 }?.path
        }
        // Countries differ by a year.
        return same.filter { it.year != null && abs(it.year - about) <= 1 }
            .minByOrNull { abs((it.year ?: 0) - about) }?.path
    }

    @Throws(IOException::class)
    private fun ask(address: HttpUrl, token: String): JSONObject {
        val request = Request.Builder().url(address).header("User-Agent", userAgent)
            .header("Authorization", "Bearer $token").build()
        return client.newCall(request).execute().use { answer ->
            if (answer.code == HTTP_UNAUTHORIZED || answer.code == HTTP_FORBIDDEN) {
                throw TokenRefusedException()
            }
            if (!answer.isSuccessful) throw IOException("TMDB answered ${answer.code}")
            parse(answer.body.string())
        }
    }

    @Throws(IOException::class)
    private fun parse(text: String) = try {
        JSONObject(text)
    } catch (e: JSONException) {
        throw IOException("Not understood", e)
    }

    @Throws(IOException::class)
    fun picture(path: String): ByteArray {
        val address = pictures.newBuilder().addPathSegment(path.removePrefix("/")).build()
        val request = Request.Builder().url(address).header("User-Agent", userAgent).build()
        return client.newCall(request).execute().use { answer ->
            if (!answer.isSuccessful) throw IOException("TMDB answered ${answer.code}")
            answer.body.bytes()
        }
    }

    companion object {
        private const val YEAR_LENGTH = 4
        private val NAMES = listOf("title", "original_title", "name", "original_name")
        private val TOKEN = Regex("[A-Za-z0-9_-]{10,}\\.[A-Za-z0-9_-]{20,}\\.[A-Za-z0-9_-]{20,}")
        internal val PATH = Regex("/[A-Za-z0-9_-]+\\.(jpg|jpeg|png)", RegexOption.IGNORE_CASE)
        private const val WHICH = "complete|entire|first|second|third|fourth|fifth|sixth|seventh|" +
            "eighth|ninth|tenth|eleventh|twelfth|final"
        private const val NUMBER = "one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve"
        private val SEASON = Regex(
            "[\\s,:(\\-]*\\b(the )?(($WHICH) )*(seasons?|series)\\b\\s*" +
                "($NUMBER|[\\d\\s,&\\-]*)\\)?\\s*$",
            RegexOption.IGNORE_CASE
        )

        /** The long token, not the short key beside it, which could only go in an address. */
        fun isToken(text: String) = TOKEN.matches(text)

        /** The disc of a season is named after it, but TMDB lists the show. */
        internal fun showOf(name: String) = name.replace(SEASON, "").ifEmpty { name }
    }
}
