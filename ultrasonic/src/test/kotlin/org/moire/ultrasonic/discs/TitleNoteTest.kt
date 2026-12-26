/*
 * TitleNoteTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.moire.ultrasonic.discs.TitleNote.What
import org.robolectric.RobolectricTestRunner

/** Ratings, statuses and play times; the sample and the totals are the ones of Disctop's docs. */
@RunWith(RobolectricTestRunner::class)
class TitleNoteTest {
    @get:Rule
    val temporary = TemporaryFolder()

    private val folder = Folder()
    private var time = 1000L

    private fun shelf(id: String) =
        TitleShelf(temporary.newFolder(), DiscDevice({ id }, id), { folder }, { ++time })

    private val phone by lazy { shelf("phone") }
    private val desktop by lazy { shelf("desktop") }

    private fun sample(name: String) =
        checkNotNull(javaClass.classLoader).getResource("discs/$name").readText()

    private fun samples() {
        folder.texts["titles-pc.jsonl"] = sample("owned-titles-sample.jsonl")
        folder.texts["steam-pc.jsonl"] = sample("steam-games-sample.jsonl")
        folder.texts["title-notes-pc.jsonl"] = sample("title-notes-sample.jsonl")
        phone.refresh()
    }

    private fun TitleShelf.facts(kind: TitleKind, name: String, year: Int? = null): TitleFacts {
        refresh()
        return state.value.book.factsOf(Named(kind, name, year))
    }

    private fun game(name: String, year: Int? = null) = Title(TitleKind.GAME, "Switch", name, year)

    private fun Title.rated(value: Int) = TitleNote(named, What.RATING, "$value")

    @Test
    fun `the sample of Disctop is read`() {
        samples()
        assertEquals(
            TitleFacts(9, "finished", "2026-12-20"),
            phone.facts(TitleKind.MOVIE, "Blade Runner", 1982)
        )
        // On Steam without a year, so what was said about the one of 2018 is about this one.
        val celeste = phone.facts(TitleKind.GAME, "Celeste")
        assertEquals("started", celeste.status)
        assertEquals(750, celeste.minutes)
        val portal = phone.facts(TitleKind.GAME, "Portal 2")
        assertEquals(listOf("Steam", "Playnite"), portal.times.map { it.source })
        assertEquals(800, portal.minutes)
        assertNull(phone.facts(TitleKind.GAME, "Ico", 2001).rating)
    }

    @Test
    fun `time that is in several places counts once`() {
        fun total(vararg times: PlayedOn) = PlayedOn.total(times.toList())
        val steam = PlayedOn("Steam", 754)
        val withSteam = listOf("steam")
        assertEquals(854, total(steam, PlayedOn("Switch", 100)))
        assertEquals(800, total(steam, PlayedOn("Playnite", 800, withSteam)))
        assertEquals(754, total(steam, PlayedOn("Playnite", 700, withSteam)))
        val galaxy = PlayedOn("Galaxy", 900, withSteam)
        assertEquals(946, total(steam, PlayedOn("Playnite", 800, withSteam), galaxy))
        val both = PlayedOn("Playnite", 1000, listOf("Galaxy", "Steam"))
        assertEquals(1000, total(steam, galaxy, both))
        assertEquals(1000, total(steam, galaxy, both.copy(includes = listOf("Galaxy"))))
        val a = PlayedOn("A", 50, listOf("B"))
        val b = PlayedOn("B", 80, listOf("A"))
        assertEquals(80, total(a, b))
        assertEquals(100, total(a, b, PlayedOn("C", 100, listOf("A"))))
        assertEquals(5, total(PlayedOn("A", 5, listOf("A", "gone"))))
        assertEquals(0, total())
    }

    @Test
    fun `a rating here and a status there both stay, and both can go`() {
        val ico = game("Ico", 2001)
        phone.own(ico)
        phone.say(ico.rated(7), true)
        desktop.refresh()
        desktop.say(TitleNote(ico.named, What.STATUS, "started"), true)
        val facts = phone.facts(TitleKind.GAME, "Ico", 2001)
        assertEquals(7 to "started", facts.rating to facts.status)
        phone.say(ico.rated(7), false)
        assertEquals(TitleFacts(status = "started"), desktop.facts(TitleKind.GAME, "Ico", 2001))
    }

    @Test
    fun `remakes keep their own facts, and a year that is found later keeps the old ones`() {
        val old = game("Doom", 1993)
        phone.own(old)
        // Said when no year was known.
        phone.say(TitleNote(old.copy(year = null).named, What.RATING, "8"), true)
        assertEquals(8, phone.facts(TitleKind.GAME, "Doom", 1993).rating)
        phone.own(game("Doom", 2016))
        phone.say(game("Doom", 2016).rated(10), true)
        assertEquals(8, phone.facts(TitleKind.GAME, "Doom", 1993).rating)
        assertEquals(10, phone.facts(TitleKind.GAME, "Doom", 2016).rating)
    }

    @Test
    fun `a corrected name takes its facts along, unless another copy still has it`() {
        val wrong = game("Icco", 2001)
        phone.own(wrong)
        phone.say(wrong.rated(9), true)
        phone.correct(wrong, wrong.copy(name = "Ico"))
        assertEquals(9, phone.facts(TitleKind.GAME, "Ico", 2001).rating)
        assertTrue(phone.state.value.notes.single { it.about.name == "Icco" }.removed)

        val dvd = Title(TitleKind.MOVIE, "dvd", "Dune", 1984)
        phone.own(dvd)
        phone.own(dvd.copy(format = "vhs"))
        phone.say(dvd.rated(4), true)
        phone.correct(dvd, dvd.copy(name = "Dune, long version"))
        assertEquals(4, phone.facts(TitleKind.MOVIE, "Dune", 1984).rating)
        assertEquals(4, phone.facts(TitleKind.MOVIE, "Dune, long version", 1984).rating)
    }

    @Test
    fun `a game that is taken off the shelf and added again has its facts back`() {
        val ico = game("Ico", 2001)
        phone.own(ico)
        phone.say(ico.rated(9), true)
        phone.disown(ico)
        phone.own(ico)
        assertEquals(9, phone.facts(TitleKind.GAME, "Ico", 2001).rating)
    }

    @Test
    fun `time from the Steam list stands above a line with it, and unknown facts are kept`() {
        samples()
        val portal = Named(TitleKind.GAME, "Portal 2", null)
        phone.say(TitleNote(portal, What.TIME, time = PlayedOn("steam", 5)), true)
        assertEquals(800, phone.facts(TitleKind.GAME, "Portal 2").minutes)
        val odd = "{\"kind\":\"game\",\"title\":\"Ico\",\"what\":\"mood\",\"value\":3}"
        val own = temporary.newFolder()
        java.io.File(own, "title-notes.jsonl").writeText(
            "{\"type\":\"discus-title-notes\",\"version\":1}\n$odd\n"
        )
        TitleShelf(own, DiscDevice({ "tablet" }, "tablet"), { folder }, { ++time }).refresh()
        assertTrue(odd in folder.texts.getValue("title-notes-tablet.jsonl"))
        // Changing what Playnite says keeps what it includes.
        val now = phone.state.value.book.lastOf(portal).getValue("time|playnite")
        phone.say(now.copy(time = now.time?.copy(minutes = 900)), true)
        val line = folder.texts.getValue("title-notes-phone.jsonl").lines().first { "900" in it }
        assertTrue(line, "includes" in line)
        assertFalse(line, "removed" in line)
    }
}
