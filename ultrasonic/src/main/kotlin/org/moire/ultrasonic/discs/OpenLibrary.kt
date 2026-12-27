/*
 * OpenLibrary.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.discs

import java.io.IOException
import java.util.concurrent.TimeUnit
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.metadata.items
import org.moire.ultrasonic.metadata.text

/**
 * Looks books up at Open Library, free and without an account. Only the ISBN or the title is sent,
 * and only when the user asks for it. Every call blocks.
 */
class OpenLibrary(private val client: OkHttpClient, private val agent: String) {
    data class Book(
        val title: String,
        val by: String?,
        /** When the work came out first, not this edition. */
        val year: Int?,
        val cover: Int?,
        val pages: Int?
    )

    private var last = 0L

    /** By an ISBN if [query] is one, else by title. */
    @Synchronized
    @Throws(IOException::class)
    fun find(query: String): List<Book> {
        val isbn = Isbn.cleaned(query)?.takeIf(Isbn::isBook)
        val found = booksIn(
            get(
                "$SITE/search.json".toHttpUrl().newBuilder()
                    .addQueryParameter("q", if (isbn != null) "isbn:$isbn" else query)
                    .addQueryParameter("limit", "10").addQueryParameter("fields", FIELDS).build()
            ).orEmpty()
        )
        if (isbn == null || found.isEmpty()) return found
        // The search only knows how many pages most editions have.
        val pages = get("$SITE/isbn/$isbn.json".toHttpUrl())?.let(::pagesIn)
        return found.take(1).map { it.copy(pages = pages ?: it.pages) }
    }

    private fun get(url: HttpUrl): String? {
        val wait = last + TimeUnit.SECONDS.toMillis(1) - System.currentTimeMillis()
        if (wait > 0) Thread.sleep(wait)
        last = System.currentTimeMillis()
        val request = Request.Builder().url(url).header("User-Agent", agent).build()
        return client.newCall(request).execute().use {
            when {
                it.isSuccessful -> it.body.string()
                it.code == NOT_FOUND -> null
                else -> throw IOException("Open Library answered ${it.code}")
            }
        }
    }

    companion object {
        const val SITE = "https://openlibrary.org"
        private const val NOT_FOUND = 404
        private const val FIELDS =
            "key,title,author_name,first_publish_year,cover_i,number_of_pages_median"

        fun booksIn(json: String): List<Book> = read(json)?.optJSONArray("docs").items()
            .mapNotNull {
                val authors = it.optJSONArray("author_name") ?: JSONArray()
                val by = List(authors.length()) { at -> authors.optString(at) }.joinToString()
                Book(
                    it.text("title") ?: return@mapNotNull null,
                    by.ifEmpty { null },
                    it.number("first_publish_year"),
                    it.number("cover_i"),
                    it.number("number_of_pages_median")
                )
            }

        fun pagesIn(json: String): Int? = read(json)?.number("number_of_pages")

        private fun read(json: String) = try {
            JSONObject(json)
        } catch (@Suppress("SwallowedException") e: JSONException) {
            null
        }
    }
}

/** The number of a book, which is also its barcode. */
object Isbn {
    private const val OLD = 10
    private const val NEW = 13
    private const val PRICE = 5
    private const val ELEVEN = 11
    private const val THREE = 3

    fun isBook(code: String) =
        code.length == NEW && (code.startsWith("978") || code.startsWith("979"))

    /** As 13 digits, without the price some scanners add; what is no ISBN keeps its digits. */
    fun cleaned(text: String): String? {
        val code = text.uppercase().filter { it in '0'..'9' || it == 'X' }
        val whole = code.take(NEW)
        return when {
            code.length == NEW + PRICE && isBook(whole) -> whole
            isOld(code) -> ("978" + code.take(OLD - 1)).let { it + check(it) }
            else -> code.filter { it != 'X' }.ifEmpty { null }
        }
    }

    private fun isOld(code: String): Boolean {
        if (code.length != OLD || 'X' in code.dropLast(1)) return false
        val sum = code.withIndex().sumOf { (at, digit) ->
            (OLD - at) * (if (digit == 'X') OLD else digit.digitToInt())
        }
        return sum % ELEVEN == 0
    }

    private fun check(twelve: String): Int {
        val sum = twelve.withIndex().sumOf { (at, digit) ->
            digit.digitToInt() * (if (at % 2 == 0) 1 else THREE)
        }
        return (OLD - sum % OLD) % OLD
    }
}
