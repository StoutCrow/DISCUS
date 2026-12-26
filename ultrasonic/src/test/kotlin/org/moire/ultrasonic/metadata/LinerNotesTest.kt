/*
 * LinerNotesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class LinerNotesTest {
    @get:Rule
    val folder = TemporaryFolder()
    private val asked = ArrayList<String>()
    private val agents = HashMap<String, String?>()

    /** Answers a url with the first of [answers] whose key is in it, else with "not found". */
    private fun lookup(vararg answers: Pair<String, String>): LinerLookup {
        val client = OkHttpClient.Builder().addInterceptor { chain ->
            val url = chain.request().url.toString()
            asked += url
            agents[chain.request().url.host] = chain.request().header("User-Agent")
            val body = answers.firstOrNull { it.first in url }?.second
            Response.Builder().request(chain.request()).protocol(Protocol.HTTP_1_1)
                .code(if (body == null) 404 else 200).message("")
                .body(body.orEmpty().toResponseBody()).build()
        }.build()
        val agent = { host: String -> LookupContact.agent("1", host, "someone@example.com") }
        val sites = ArtistLookup(client, agent, RequestLimiter(0, { 0 }, {}), pause = {})
        return LinerLookup(sites, LinerStore(folder.root))
    }

    private val search = """{"releases":[
        {"id":"live","title":"The Album","status":"Official","track-count":2,
         "artist-credit":[{"name":"The Band"}],
         "release-group":{"primary-type":"Album","secondary-types":["Live"]}},
        {"id":"other","title":"The Album","artist-credit":[{"name":"Someone Else"}]},
        {"id":"right","title":"The Album (Deluxe Edition)","status":"Official","track-count":2,
         "date":"1999-05-01","artist-credit":[{"name":"The Band"}],
         "release-group":{"primary-type":"Album"}}]}"""

    private val release = """{"id":"right","date":"1999-05-01","country":"XE",
        "release-group":{"id":"group","first-release-date":"1998-01-02"},
        "label-info":[{"label":{"name":"Label"},"catalog-number":"L 1"}],
        "cover-art-archive":{"artwork":true,"back":true},
        "relations":[{"type":"photography","artist":{"name":"Pat"}}],
        "media":[{"format":"CD","tracks":[
          {"recording":{"relations":[
             {"type":"instrument","attributes":["bass guitar"],"artist":{"name":"Bo"}},
             {"type":"performance","work":{"relations":[
                {"type":"composer","artist":{"name":"Cy"}}]}}]}},
          {"recording":{"relations":[
             {"type":"performance","work":{"relations":[
                {"type":"writer","artist":{"name":"Cy"}}]}}]}}]}]}"""

    private val art = """{"images":[
        {"types":["Front"],"thumbnails":{"500":"http://pictures.example/front.jpg"}},
        {"types":["Booklet"],"thumbnails":{"500":"http://pictures.example/in.jpg"}},
        {"types":["Back"],"thumbnails":{"500":"http://pictures.example/back.jpg"}}]}"""

    @Test
    fun `the right edition with its credits, pictures and story`() {
        val lookup = lookup(
            "release?" to search,
            "ws/2/release/right" to release,
            "coverartarchive.org" to art,
            "pictures.example" to "picture",
            "release-group/group" to """{"relations":[{"type":"wikidata",
                "url":{"resource":"https://www.wikidata.org/wiki/Q42"}}]}""",
            "wbgetentities" to """{"entities":{"Q42":{"sitelinks":
                {"enwiki":{"title":"The Album"}}}}}""",
            "wikipedia.org" to """{"query":{"pages":[{"extract":
                "Intro.\n\n== Recording ==\nIn a barn.\n\n== Reception ==\nGood."}]}}"""
        )
        val notes = lookup.notes("The Band", "The Album", 2, 1999)
        assertEquals("https://musicbrainz.org/release/right", notes.url)
        assertEquals("1998-01-02", notes.firstReleased)
        assertEquals("1999-05-01, Europe, CD", notes.edition)
        assertEquals(listOf("Label L 1"), notes.labels)
        assertEquals(
            listOf(
                LinerCredit("Written by", "Cy", ""),
                LinerCredit("Bass guitar", "Bo", "1"),
                LinerCredit("Photography", "Pat", "")
            ),
            notes.credits
        )
        assertEquals(listOf("Back cover", "Booklet"), notes.images.map { it.caption })
        assertEquals("picture", lookup.store.picture(notes.images[0].file).readText())
        assertEquals(
            listOf(LinerStory("", "Intro."), LinerStory("Recording", "In a barn.")),
            notes.story
        )
        // Kept: the second time nothing is asked.
        asked.clear()
        assertEquals(notes, lookup.notes("The Band", "The Album", 2, 1999))
        assertTrue(asked.isEmpty())
        // The address goes to MusicBrainz and Wikipedia alone.
        assertEquals(
            setOf("musicbrainz.org", "www.wikidata.org", "en.wikipedia.org"),
            agents.filterValues { "someone@example.com" in it.orEmpty() }.keys
        )
    }

    @Test
    fun `an album nobody knows is asked about again after a month`() {
        assertFalse(lookup("release?" to search).notes("Nobody", "The Album", 2, 0).found)
        assertFalse(checkNotNull(LinerStore(folder.root).kept("Nobody", "The Album")).found)
        val later = System.currentTimeMillis() + 31L * 24 * 60 * 60 * 1000
        assertNull(LinerStore(folder.root) { later }.kept("Nobody", "The Album"))
    }

    @Test
    fun `tracks are told in ranges`() {
        val all = listOf(1, 3, 4, 5).map { RawCredit("Vocals", "A", it) }
        assertEquals("1, 3-5", LinerCredits.group(all, 9).single().tracks)
        assertEquals("", LinerCredits.group(all, 4).single().tracks)
    }

    @Test
    fun `an address that can be used`() {
        assertTrue(LookupContact.isOk("someone@example.com"))
        assertTrue(LookupContact.isOk("https://example.com/me"))
        listOf("", "someone", "a@b", "a@b.c\nX: y", "a b@c.de").forEach {
            assertFalse(it, LookupContact.isOk(it))
        }
    }

    @Test
    fun `it is kept on the phone, outside the settings`() {
        val context = bootstrapTestUApp()
        whenever(context.noBackupFilesDir).thenReturn(folder.root)
        assertFalse(LookupContact.isSet)
        LookupContact.address = " someone@example.com "
        assertEquals("someone@example.com", LookupContact.address)
        LookupContact.address = ""
        assertFalse(LookupContact.isSet)
    }
}
