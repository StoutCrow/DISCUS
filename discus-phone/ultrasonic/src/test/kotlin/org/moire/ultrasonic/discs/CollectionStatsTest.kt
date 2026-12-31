/*
 * CollectionStatsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.discs

import java.time.YearMonth
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.discs.TitleNote.What
import org.moire.ultrasonic.service.YearGames
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class CollectionStatsTest {
    private fun game(name: String, year: Int? = null, addedAt: Long = 0) =
        Title(TitleKind.GAME, "PC", name, year, addedAt = addedAt)

    private fun movie(name: String, year: Int? = null, isTv: Boolean = false) =
        Title(TitleKind.MOVIE, "dvd", name, year, isTv = isTv)

    private fun Title.finished(date: String?) = status("finished", date)
    private fun Title.status(word: String, date: String?) =
        TitleNote(named, What.STATUS, value = word, date = date)
    private fun Title.rated(rating: Int) = TitleNote(named, What.RATING, value = "$rating")
    private fun Title.played(minutes: Long) =
        TitleNote(named, What.TIME, time = PlayedOn("Console", minutes))

    @Test
    fun `copies are one title, with the time of Steam`() {
        val late = game("PORTAL 2", 2011, addedAt = 9)
        val state = TitleShelf.State(
            listOf(late, game("Portal 2", addedAt = 5).copy(format = "Xbox 360")),
            listOf(SteamGame(620, "Portal 2", 700), SteamGame(70, "Half-Life", 60)),
            listOf(late.played(54))
        )
        val stats = CollectionStats.of(state)
        assertEquals(listOf("Portal 2", "Half-Life"), stats.mostPlayed.map { it.name })
        assertEquals(listOf(754L, 60L), stats.mostPlayed.map { it.minutes })
        assertEquals(2011, stats.mostPlayed[0].year)
    }

    @Test
    fun `the best rated and the finished ones in their order`() {
        val a = movie("Amelie")
        val b = movie("Brazil")
        val show = movie("Cosmos", isTv = true)
        val stats = CollectionStats.of(
            TitleShelf.State(
                listOf(a, b, show),
                notes = listOf(
                    b.rated(9),
                    a.rated(9),
                    show.rated(10),
                    a.finished("2026-11-02"),
                    b.finished("2026-12-03"),
                    show.finished("soon")
                )
            )
        )
        assertEquals(listOf("Cosmos", "Amelie", "Brazil"), stats.bestRated.map { it.name })
        assertEquals(
            listOf(YearMonth.of(2026, 12), YearMonth.of(2026, 11), null),
            stats.finished.map { it.first }
        )
    }

    private val file = """{"type":"discus-play-months","version":1,"device":"1","name":"PC"}
{"kind":"game","title":"Portal 2","since":"2026-12-26","start":754,"months":{"2027-01":800,"2027-03":910}}
{"kind":"movie","title":"No","since":"2026-12-26","start":1}
{"kind":"game","title":"Metroid Prime","year":2002,"since":"2027-02-03","start":0,"months":{"2027-02":315}}
"""

    @Test
    fun `only what was played in a year counts for it`() {
        val months = checkNotNull(PlayMonths.games(file))
        assertEquals(listOf(156L, 315L), months.map { it.minutesIn(2027) })
        assertEquals(listOf(0L, 0L), months.map { it.minutesIn(2026) })
        assertEquals(listOf(0L, 0L), months.map { it.minutesIn(2028) })
        assertNull(PlayMonths.games("""{"type":"other","version":1}"""))

        val stopped = game("Stopped")
        val state = TitleShelf.State(
            listOf(game("Portal 2", 2011), game("Metroid Prime", 2002), stopped, game("Never")),
            notes = listOf(stopped.status("stopped", "2027-05-01"))
        )
        val games = YearGames(CollectionStats.of(state), months)
        assertEquals(setOf(2027), games.years)
        assertEquals(
            listOf("Metroid Prime" to 315L, "Portal 2" to 156L, "Stopped" to 0L),
            games.of(2027).map { it.title.name to it.minutes }
        )
    }
}
