/*
 * Airwaves.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.air

import android.util.Xml
import java.io.ByteArrayInputStream
import java.io.IOException
import java.time.LocalDate
import java.time.OffsetDateTime
import java.time.format.DateTimeFormatter
import java.time.format.DateTimeParseException
import java.util.Locale
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okio.Buffer
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.metadata.items
import org.moire.ultrasonic.metadata.text
import org.moire.ultrasonic.util.SongText
import org.xmlpull.v1.XmlPullParser
import org.xmlpull.v1.XmlPullParserException

// Radio and podcasts. None of this is a Track: it never reaches the queue, the listening history,
// scrobbles, likes or mixes.

data class Station(
    val name: String,
    val url: String,
    val art: String? = null,
    val about: String = ""
)

/** [seconds] is 0 when the feed doesn't tell. */
data class Episode(
    val id: String,
    val title: String,
    val url: String,
    val published: LocalDate? = null,
    val seconds: Int = 0,
    val art: String? = null
)

data class Show(
    val feed: String,
    val title: String,
    val author: String = "",
    val art: String? = null,
    val episodes: List<Episode> = emptyList(),
    val speed: Float = 1f
)

/** What was found is not what was looked for; the user can do something about it. */
class NotOnAirException(val reason: Reason) : IOException(reason.name) {
    enum class Reason { NO_FEED, NO_STREAM, NOT_WEB }
}

/**
 * The free station directory, podcast search and feeds, as in Disctop. No account is needed, and
 * only the app's name is sent with a request. Every call blocks.
 */
class Airwaves(private val client: OkHttpClient, private val agent: String) {
    @Throws(IOException::class)
    fun stations(query: String): List<Station> {
        fun ask(by: String, term: String) = stationsIn(
            text(
                STATIONS.toHttpUrl().newBuilder().addQueryParameter(by, term)
                    .addQueryParameter("limit", "60").addQueryParameter("hidebroken", "true")
                    .addQueryParameter("order", "clickcount").addQueryParameter("reverse", "true")
                    .build()
            )
        )
        val named = ask("name", query)
        // A word like "jazz" is a kind of station as much as a name.
        val more = if (named.size < FEW) ask("tag", query.lowercase()) else emptyList()
        return (named + more).distinctBy { it.url }
    }

    /** From Apple's open podcast search; the episodes come from the feed, once it is opened. */
    @Throws(IOException::class)
    fun shows(query: String): List<Show> = showsIn(
        text(
            SHOWS.toHttpUrl().newBuilder().addQueryParameter("media", "podcast")
                .addQueryParameter("limit", "40").addQueryParameter("term", query).build()
        )
    )

    @Throws(IOException::class)
    fun feed(address: String): Show {
        val url = webUrl(address) ?: throw NotOnAirException(NotOnAirException.Reason.NOT_WEB)
        return feedIn(open(url).use { it.limited(MOST_FEED) }, address)
    }

    /** The stream behind an address, which may be a list (.pls, .m3u), by the name it gives. */
    @Suppress("ThrowsCount")
    @Throws(IOException::class)
    fun station(address: String): Station {
        val whole = if ("://" in address) address.trim() else "http://" + address.trim()
        val url = webUrl(whole) ?: throw NotOnAirException(NotOnAirException.Reason.NOT_WEB)
        open(url).use { answer ->
            val type = answer.header("Content-Type").orEmpty().substringBefore(';').trim()
            val path = url.encodedPath.lowercase()
            if (path.endsWith(".pls") || path.endsWith(".m3u") || type in LISTS) {
                val first = firstIn(answer.limited(MOST_LIST).decodeToString())
                return Station(url.host, first ?: throw noStream())
            }
            if (type.startsWith("text/") || type in HLS) throw noStream()
            val name = answer.header("icy-name")?.trim()?.ifEmpty { null }
            return Station(name ?: url.host, whole)
        }
    }

    private fun noStream() = NotOnAirException(NotOnAirException.Reason.NO_STREAM)

    private fun open(url: HttpUrl): Response {
        val request = Request.Builder().url(url).header("User-Agent", agent).build()
        val answer = client.newCall(request).execute()
        if (answer.isSuccessful) return answer
        answer.close()
        throw IOException("${url.host} answered ${answer.code}")
    }

    private fun text(url: HttpUrl) = open(url).use { it.limited(MOST_JSON) }.decodeToString()

    /** A stream has no end, and a feed should have one. */
    private fun Response.limited(most: Long): ByteArray {
        val all = Buffer()
        while (all.size < most && body.source().read(all, CHUNK) >= 0) Unit
        return all.readByteArray()
    }

    companion object {
        private const val STATIONS = "https://all.api.radio-browser.info/json/stations/search"
        private const val SHOWS = "https://itunes.apple.com/search"
        private const val FEW = 10
        private const val CHUNK = 16L * 1024
        private const val MOST_LIST = 64L * 1024
        private const val MOST_JSON = 4L * 1024 * 1024
        private const val MOST_FEED = 20L * 1024 * 1024
        private const val MOST_EPISODES = 500
        private const val MINUTE = 60
        private const val ITUNES = "http://www.itunes.com/dtds/podcast-1.0.dtd"
        private const val RELAXED = "http://xmlpull.org/v1/doc/features.html#relaxed"
        private val LISTS = setOf("audio/x-scpls", "audio/x-mpegurl", "audio/mpegurl")
        private val HLS = setOf("application/vnd.apple.mpegurl", "application/x-mpegurl")
        private val DATE = DateTimeFormatter.ofPattern("d MMM yyyy HH:mm[:ss] Z", Locale.US)
        private val ZONES = mapOf(
            "GMT" to "+0000", "UTC" to "+0000", "UT" to "+0000", "Z" to "+0000",
            "EST" to "-0500", "EDT" to "-0400", "CST" to "-0600", "CDT" to "-0500",
            "MST" to "-0700", "MDT" to "-0600", "PST" to "-0800", "PDT" to "-0700"
        )

        /** Only web addresses are followed: nothing found may point the player at a file. */
        fun webUrl(text: String?): HttpUrl? = text?.trim()?.toHttpUrlOrNull()

        private fun web(text: String?) = text?.trim()?.takeIf { webUrl(it) != null }

        fun stationsIn(json: String): List<Station> = array(json).items().mapNotNull {
            val url = web(it.text("url_resolved") ?: it.text("url"))
            val name = it.text("name")?.trim()
            // This player can't read streams that come in pieces.
            if (url == null || name.isNullOrEmpty() || it.optInt("hls") == 1) return@mapNotNull null
            val speed = it.optInt("bitrate").takeIf { kbps -> kbps > 0 }?.let { k -> "$k kbps" }
            val codec = it.text("codec")?.takeIf { codec -> codec != "UNKNOWN" }
            Station(
                name,
                url,
                web(it.text("favicon")),
                SongText.line(it.text("country"), codec, speed)
            )
        }

        fun showsIn(json: String): List<Show> =
            read(json, ::JSONObject).optJSONArray("results").items().mapNotNull {
                val feed = web(it.text("feedUrl"))
                val title = it.text("collectionName")
                if (feed == null || title == null) return@mapNotNull null
                val art = it.text("artworkUrl600") ?: it.text("artworkUrl100")
                Show(feed, title, it.text("artistName").orEmpty(), web(art))
            }

        private fun array(json: String) = read(json, ::JSONArray)

        private fun <A> read(json: String, make: (String) -> A): A = try {
            make(json)
        } catch (e: JSONException) {
            throw IOException("Not the answer that was expected", e)
        }

        fun firstIn(list: String): String? = list.lines().map { it.trim() }
            .map { if (it.startsWith("File", true)) it.substringAfter('=', it) else it }
            .firstNotNullOfOrNull(::web)

        /** The episodes of a feed, newest first. */
        fun feedIn(xml: ByteArray, address: String): Show {
            val parser = Xml.newPullParser()
            parser.setFeature(XmlPullParser.FEATURE_PROCESS_NAMESPACES, true)
            // Many feeds have things in them that XML doesn't know.
            parser.setFeature(RELAXED, true)
            parser.setInput(ByteArrayInputStream(xml), null)
            val show = try {
                FeedReader(parser).read(address)
            } catch (e: XmlPullParserException) {
                throw NotOnAirException(NotOnAirException.Reason.NO_FEED).apply { initCause(e) }
            } ?: throw NotOnAirException(NotOnAirException.Reason.NO_FEED)
            val episodes = show.episodes.sortedByDescending { it.published ?: LocalDate.MIN }
            return show.copy(episodes = episodes.take(MOST_EPISODES))
        }

        /** The day where it was published. */
        fun day(text: String?): LocalDate? {
            // Feeds get the weekday wrong, and then nothing reads the date.
            val date = text.orEmpty().substringAfter(',').trim()
            val zone = date.substringAfterLast(' ')
            val known = ZONES[zone]?.let { date.removeSuffix(zone) + it } ?: date
            return try {
                OffsetDateTime.parse(known, DATE).toLocalDate()
            } catch (@Suppress("SwallowedException") e: DateTimeParseException) {
                null
            }
        }

        /** "3723", "62:03" or "1:02:03"; 0 when it is something else. */
        fun seconds(text: String?): Int = text.orEmpty().trim().split(':').fold(0.0) { all, part ->
            all * MINUTE + (part.toDoubleOrNull() ?: return 0)
        }.toInt()
    }

    private class FeedReader(private val parser: XmlPullParser) {
        private var title: String? = null
        private var author: String? = null
        private var art: String? = null
        private val episodes = ArrayList<Episode>()

        /** Null when there is no channel in it. */
        fun read(address: String): Show? {
            var inChannel = false
            while (parser.next() != XmlPullParser.END_DOCUMENT) {
                if (parser.eventType != XmlPullParser.START_TAG) continue
                if (parser.name == "channel") {
                    inChannel = true
                } else if (inChannel) {
                    part()
                }
            }
            if (!inChannel) return null
            return Show(address, title ?: address, author.orEmpty(), art, episodes)
        }

        private fun part() {
            val isItunes = parser.namespace == ITUNES
            when (parser.name) {
                "item" -> episode()?.let(episodes::add)
                "title" -> text().let { if (title == null && !isItunes) title = it }
                "author" -> text().let { if (isItunes) author = it }
                "image" -> if (isItunes) art = web(href()) ?: art else art = art ?: urlInside()
                else -> skip()
            }
        }

        @Suppress("CyclomaticComplexMethod") // one line for each part
        private fun episode(): Episode? {
            var audio: String? = null
            var id: String? = null
            var name: String? = null
            var day: LocalDate? = null
            var length = 0
            var picture: String? = null
            inside {
                val isItunes = parser.namespace == ITUNES
                when (parser.name) {
                    "enclosure" ->
                        audio =
                            web(parser.getAttributeValue(null, "url")).also { skip() }

                    "guid" -> id = text()

                    "title" -> text().let { if (name == null || !isItunes) name = it }

                    "pubDate" -> day = day(text())

                    "duration" -> length = seconds(text())

                    "image" -> picture = web(href()).also { skip() }

                    else -> skip()
                }
            }
            // Without sound it is something written in the same feed.
            val url = audio ?: return null
            return Episode(id ?: url, name ?: url, url, day, length, picture)
        }

        private fun href(): String? = parser.getAttributeValue(null, "href")

        private fun urlInside(): String? {
            var url: String? = null
            inside { if (parser.name == "url") url = web(text()) else skip() }
            return url
        }

        /** Calls [each] at the start of every part, which has to read it to its end. */
        private fun inside(each: () -> Unit) {
            val depth = parser.depth
            while (parser.next() != XmlPullParser.END_DOCUMENT) {
                if (parser.eventType == XmlPullParser.END_TAG && parser.depth <= depth) return
                if (parser.eventType == XmlPullParser.START_TAG) each()
            }
        }

        private fun skip(): Unit = inside { skip() }

        private fun text(): String? {
            val depth = parser.depth
            val text = StringBuilder()
            while (parser.next() != XmlPullParser.END_DOCUMENT) {
                if (parser.eventType == XmlPullParser.END_TAG && parser.depth <= depth) break
                if (parser.eventType == XmlPullParser.TEXT) text.append(parser.text)
            }
            return text.trim().toString().ifEmpty { null }
        }
    }
}
