/*
 * TitleShelfTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.File
import java.io.IOException
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Movies, games and Steam games as Disctop shares them; the samples are the ones of its docs. */
@RunWith(RobolectricTestRunner::class)
class TitleShelfTest {
    @get:Rule
    val temporary = TemporaryFolder()

    private val folder = Folder()
    private var time = 1000L

    private fun shelf(
        id: String,
        own: File = temporary.newFolder(),
        clock: () -> Long = {
            ++time
        }
    ) = TitleShelf(own, DiscDevice({ id }, id), { folder }, clock)

    private val phone by lazy { shelf("phone") }
    private val desktop by lazy { shelf("desktop") }
    private val ico = Title(TitleKind.GAME, "PlayStation 2", "Ico", 2001)

    private fun sample(name: String) =
        checkNotNull(javaClass.classLoader).getResource("discs/$name").readText()

    private fun TitleShelf.names(): List<String> {
        refresh()
        return state.value.titles.map { "${it.name} ${it.formatName}" }
    }

    @Test
    fun `the samples of Disctop are read, without what was removed`() {
        folder.texts["titles-pc.jsonl"] = sample("owned-titles-sample.jsonl")
        folder.texts["steam-pc.jsonl"] = sample("steam-games-sample.jsonl")
        assertEquals(
            listOf(
                "Blade Runner Blu-ray",
                "Dune DVD",
                "Dune 4K Blu-ray",
                "Fargo, season 1 DVD",
                "Ico PlayStation 2"
            ),
            phone.names()
        )
        assertEquals("Fargo, season 1", phone.state.value.titles.single { it.isTv }.name)
        assertEquals(listOf("Celeste", "Portal 2"), phone.state.value.steam.map { it.name })
        // Nothing of its own, so nothing to share.
        assertFalse(folder.texts.containsKey("titles-phone.jsonl"))
        // Unlinked on the PC: then there are no Steam games here either.
        folder.texts -= "steam-pc.jsonl"
        phone.refresh()
        assertEquals(emptyList<SteamGame>(), phone.state.value.steam)
    }

    @Test
    fun `a title shows up on the other device and goes from both`() {
        phone.own(ico)
        assertEquals(listOf("Ico PlayStation 2"), desktop.names())
        desktop.disown(ico.copy(name = "ICO", format = "Playstation-2"))
        assertEquals(emptyList<String>(), phone.names())
        phone.own(ico)
        assertEquals(listOf("Ico PlayStation 2"), desktop.names())
    }

    @Test
    fun `a change here wins over one from a clock that is ahead`() {
        folder.texts["titles-pc.jsonl"] = sample("owned-titles-sample.jsonl")
        assertTrue("Ico PlayStation 2" in phone.names())
        phone.disown(ico)
        assertFalse("Ico PlayStation 2" in phone.names())
        assertFalse("Ico PlayStation 2" in desktop.names())
    }

    @Test
    fun `what this version does not know stays in the lines it changes`() {
        folder.texts["titles-pc.jsonl"] = sample("owned-titles-sample.jsonl")
            .replace("\"wikidata\"", "\"signed\":true,\"wikidata\"")
        phone.refresh()
        val runner = phone.state.value.titles.first { it.name == "Blade Runner" }
        phone.correct(runner, runner.copy(barcode = "123"))
        val line = folder.texts.getValue("titles-phone.jsonl").lines()[1]
        assertTrue(line, "\"signed\":true" in line && "Q184843" in line && "\"123\"" in line)
        // Another movie after all: what was looked up for the first is not about this one.
        val now = phone.state.value.titles.first { it.name == "Blade Runner" }
        phone.correct(now, now.copy(name = "Blade Runner 2049", year = 2017))
        val added = folder.texts.getValue("titles-phone.jsonl").lines().first { "2049" in it }
        assertFalse(added, "Q184843" in added)
        assertTrue(added, "\"addedAt\":1798070400000" in added)
        assertFalse("Blade Runner Blu-ray" in desktop.names())
    }

    @Test
    fun `own lines of a later version are written back as they were`() {
        val own = temporary.newFolder()
        shelf("phone", own).own(ico)
        val odd = "{\"kind\":\"book\",  \"title\":\"Dune\"}"
        File(own, "titles.jsonl").appendText("$odd\nnot json\n")
        shelf("phone", own).own(ico.copy(name = "Okami", format = "Philips CD-i"))
        val lines = folder.texts.getValue("titles-phone.jsonl").trim().lines()
        assertEquals(listOf(odd, "not json"), lines.takeLast(2))
        assertEquals(listOf("Ico PlayStation 2", "Okami Philips CD-i"), desktop.names())
    }

    @Test
    fun `a saved file that can not be read is never written over`() {
        val own = temporary.newFolder()
        val newer = "{\"type\":\"discus-titles\",\"version\":2}\n{\"what\":1}\n"
        File(own, "titles.jsonl").writeText(newer)
        assertThrows(IOException::class.java) { shelf("phone", own).own(ico) }
        assertEquals(newer, File(own, "titles.jsonl").readText())
        assertFalse(folder.texts.containsKey("titles-phone.jsonl"))
    }

    @Test
    fun `remakes and other formats are titles of their own, the same one again is not`() {
        val movie = Title(TitleKind.MOVIE, "dvd", "Dune", 1984, barcode = "5")
        phone.own(movie)
        phone.own(movie.copy(year = 2021))
        phone.own(movie.copy(format = "bluray"))
        phone.own(movie.copy(name = "DUNE", barcode = null))
        assertEquals(3, phone.names().size)
        assertEquals("5", phone.state.value.titles.first { it.name == "DUNE" }.barcode)
    }

    @Test
    fun `without the folder titles stay on the phone, and are shared once it is back`() {
        folder.away = true
        val own = temporary.newFolder()
        shelf("phone", own).own(ico)
        assertEquals(listOf("Ico PlayStation 2"), shelf("phone", own).names())
        folder.away = false
        shelf("phone", own).refresh()
        assertEquals(listOf("Ico PlayStation 2"), desktop.names())
    }
}
