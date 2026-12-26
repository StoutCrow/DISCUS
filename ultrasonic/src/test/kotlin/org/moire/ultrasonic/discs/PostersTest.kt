/*
 * PostersTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.File
import javax.crypto.spec.SecretKeySpec
import kotlinx.coroutines.runBlocking
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.PasswordCipher
import org.robolectric.RobolectricTestRunner

/** Against a stand-in for TMDB: nothing here goes on the network. */
@RunWith(RobolectricTestRunner::class)
class PostersTest {
    @get:Rule
    val temporary = TemporaryFolder()

    private val asked = mutableListOf<Request>()
    private var code = 200
    private var results = ""
    private var now = 1_000_000_000_000L
    private val client = OkHttpClient.Builder().addInterceptor { chain ->
        asked += chain.request()
        val isPicture = chain.request().url.host == "image.tmdb.org"
        val body = if (isPicture) "picture" else """{"results":[$results]}"""
        Response.Builder().request(chain.request()).protocol(Protocol.HTTP_1_1).code(code)
            .message("").body(body.toResponseBody()).build()
    }.build()
    private val site = PosterSite(client, "test")
    private val folder by lazy { File(temporary.root, "posters") }
    private val cipher = PasswordCipher { SecretKeySpec(ByteArray(32) { 7 }, "AES") }

    private fun posters() = Posters(site, folder, cipher) { now }
    private fun movie(name: String, year: Int? = null) = Title(TitleKind.MOVIE, "dvd", name, year)

    private fun found(name: String, date: String, path: String) =
        """{"title":"$name","release_date":"$date","poster_path":"/$path.jpg"}"""

    @Test
    fun `only the same name of about the same year is taken`() {
        results = found("The Long Road Home", "1999-01-01", "other") + "," +
            found("The Long Road", "1960-01-01", "old") + "," +
            found("The Long Road", "2000-05-01", "near")
        assertEquals("/near.jpg", site.find(movie("The long road", 1999), TOKEN))
        assertNull(site.find(movie("The Long Road", 1980), TOKEN))
        assertNull(site.find(movie("The Long"), TOKEN))
    }

    @Test
    fun `a season is looked up as its show, the newest that had begun`() {
        results = listOf("1978" to "first", "2004" to "second", "2030" to "later").joinToString {
            """{"name":"Star Farm","first_air_date":"${it.first}-01-01",""" +
                """"poster_path":"/${it.second}.jpg"}"""
        }
        val disc = movie("Star Farm: The Complete Second Season", 2006).copy(isTv = true)
        assertEquals("/second.jpg", site.find(disc, TOKEN))
        assertEquals("Star Farm", asked.single().url.queryParameter("query"))
        assertEquals("Series", PosterSite.showOf("Series"))
    }

    @Test
    fun `the token is only in the header, and not at the pictures`() = runBlocking {
        results = found("Orbit", "1990-01-01", "orbit")
        val posters = posters()
        posters.turnOn(TOKEN)
        posters.fill(listOf(movie("Orbit", 1990)))
        assertTrue(asked.none { TOKEN in "${it.url}" })
        val (pictures, questions) = asked.partition { it.url.host == "image.tmdb.org" }
        assertTrue(questions.all { it.header("Authorization") == "Bearer $TOKEN" })
        assertNull(pictures.single().header("Authorization"))
        assertFalse(TOKEN in File(folder, "token").readText())
    }

    @Test
    fun `what is known is not asked again until it is too old`() = runBlocking {
        results = found("Orbit", "1990-01-01", "orbit")
        val shelf = listOf(movie("Orbit", 1990), movie("Nobody Knows It"))
        posters().run {
            turnOn(TOKEN)
            fill(shelf)
        }
        asked.clear()
        val later = posters()
        later.fill(shelf)
        assertTrue(asked.isEmpty())
        assertNotNull(later.state.value.of(shelf[0]))
        assertNull(later.state.value.of(shelf[1]))
        code = 500
        now += 151L * 24 * 60 * 60 * 1000
        later.fill(shelf)
        assertNull(later.state.value.of(shelf[0]))
        assertFalse(File(folder, "orbit.jpg").exists())
    }

    @Test
    fun `turning off leaves nothing`() = runBlocking {
        results = found("Orbit", "1990-01-01", "orbit")
        val posters = posters()
        posters.turnOn(TOKEN)
        posters.fill(listOf(movie("Orbit", 1990)))
        posters.turnOff()
        assertFalse(folder.exists())
        asked.clear()
        posters.fill(listOf(movie("Orbit", 1990)))
        assertTrue(asked.isEmpty())
        assertEquals(Posters.State(isRead = true), posters.state.value)
    }

    @Test
    fun `a refused token is not kept`() {
        code = 401
        assertThrows(TokenRefusedException::class.java) {
            runBlocking { posters().turnOn(TOKEN) }
        }
        assertFalse(File(folder, "token").exists())
        assertTrue(PosterSite.isToken(TOKEN))
        assertFalse(PosterSite.isToken("0123456789abcdef0123456789abcdef"))
    }

    private companion object {
        /** Made up, in the shape of a real one. */
        val TOKEN = listOf("a".repeat(12), "b".repeat(24), "c".repeat(24)).joinToString(".")
    }
}
