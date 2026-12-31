/*
 * ArtistLookupTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import java.io.IOException
import okhttp3.HttpUrl
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class ArtistLookupTest {
    private val sent = ArrayList<HttpUrl>()
    private val waits = ArrayList<Long>()
    private var busy = 0
    private val client = OkHttpClient.Builder().addInterceptor { chain ->
        val url = chain.request().url
        sent += url
        val body = if (busy-- > 0) null else answer(url)
        Response.Builder().request(chain.request()).protocol(Protocol.HTTP_1_1)
            .code(if (body == null) 503 else 200).message("test")
            .body(body.orEmpty().toResponseBody()).build()
    }.build()
    private val lookup =
        ArtistLookup(client, { "Test/1" }, RequestLimiter(0, { 0 }, {}), pause = { waits += it })

    private fun answer(url: HttpUrl): String = when {
        url.encodedPath.endsWith("/artist") && url.host == "musicbrainz.org" ->
            """{"artists":[
            {"id":"other","name":"Nirvana","disambiguation":"60s band"},
            {"id":"wrong","name":"Nirvana Tribute"},
            {"id":"grunge","name":"Nirvana","area":{"name":"United States"},
             "life-span":{"begin":"1987-01","end":"1994-04-05"}}]}"""

        url.queryParameter("artist") == "grunge" ->
            """{"release-groups":[
            {"title":"Nevermind","first-release-date":"1991-09-24","secondary-types":[]},
            {"title":"In Utero","first-release-date":"1993-09-21"},
            {"title":"Unplugged","first-release-date":"1994","secondary-types":["Live"]}]}"""

        url.queryParameter("artist") == "other" ->
            """{"release-groups":[{"title":"Dive Deep","first-release-date":"1970"}]}"""

        url.host == "api.listenbrainz.org" ->
            """[{"rels":{"wikidata":"https://www.wikidata.org/wiki/Q11649"}}]"""

        url.host == "www.wikidata.org" ->
            """{"entities":{"Q11649":{"sitelinks":{"enwiki":{"title":"Nirvana (band)"}}}}}"""

        url.host == "en.wikipedia.org" ->
            """{"query":{"pages":[{"extract":"One.\nTwo.\n\nThree."}]}}"""

        else -> """[{"name":"Pearl Jam"},{"name":"Hole"},{"name":"Hole"}]"""
    }

    @Test
    fun `an album in the library tells which artist of that name it is`() {
        val found = lookup.artist("Nirvana", listOf("Nevermind (Deluxe Edition)"))!!
        assertEquals("grunge", found.artist.id)
        assertEquals("United States \u00B7 1987\u20131994", found.artist.about)
        assertEquals(listOf("Nevermind", "In Utero"), found.albums.map { it.title })
        val before = sent.size
        lookup.artist("Nirvana", emptyList())
        assertEquals(before, sent.size)
    }

    @Test
    fun `the bio is the start of the linked article`() {
        val bio = lookup.bio("grunge")!!
        assertEquals("One.\n\nTwo.", bio.text)
        assertEquals("https://en.wikipedia.org/wiki/Nirvana_(band)", bio.url)
        assertEquals(listOf("Pearl Jam", "Hole"), lookup.similar("grunge"))
    }

    @Test
    fun `it waits for MusicBrainz, longer each time, and gives up`() {
        busy = 2
        assertEquals("other", lookup.artist("Nirvana", emptyList())!!.artist.id)
        assertEquals(listOf(1_000L, 2_000L), waits)
        busy = 100
        assertThrows(IOException::class.java) { lookup.artist("Someone", emptyList()) }
    }

    @Test
    fun `nobody of that name is nobody`() {
        assertNull(lookup.artist("Nirvan", emptyList()))
    }

    @Test
    fun `missing albums are newest first, without editions of one that is here`() {
        fun album(title: String, date: String) = ArtistAlbum(title, date)
        val all = listOf(
            album("Discovery", "2001-03-12"),
            album("Human After All (Remixes)", "2014"),
            album("Human After All", "2005"),
            album("Tomorrow", "2027-01-01"),
            album("Undated", ""),
            album("Alive - Live Version", "1999"),
            album("Alive", "1999")
        )
        val owned = listOf("Discovery (Deluxe Edition)", "human after all")
        assertEquals(
            listOf("Human After All (Remixes)", "Alive - Live Version", "Undated"),
            ArtistAlbums.missing(all, owned, "2026-12-24").map { it.title }
        )
    }

    @Test
    fun `names are the same with other accents and signs`() {
        assertEquals(ArtistAlbums.key("Beyonc\u00E9"), ArtistAlbums.key("beyonce"))
        assertEquals(ArtistAlbums.key("Simon & Garfunkel"), ArtistAlbums.key("Simon and Garfunkel"))
        assertEquals("!!!", ArtistAlbums.key("!!!"))
        assertEquals("Alpha", ArtistAlbums.firstArtist("Alpha feat. Beta"))
        assertEquals("Alpha", ArtistAlbums.firstArtist("Alpha; Beta"))
    }
}
