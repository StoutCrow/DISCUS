/*
 * ShelfUpgradesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.nio.file.Files
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.service.YearMedia
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class ShelfUpgradesTest {

    @Test
    fun `progress state maps TitleFacts cleanly`() {
        assertEquals(ProgressState.NOT_STARTED, ProgressState.of(TitleFacts()))
        assertEquals(
            ProgressState.NOT_STARTED,
            ProgressState.of(TitleFacts(status = TitleStatus.PLANNED.word))
        )
        assertEquals(
            ProgressState.IN_PROGRESS,
            ProgressState.of(TitleFacts(status = TitleStatus.STARTED.word))
        )
        assertEquals(
            ProgressState.FINISHED,
            ProgressState.of(TitleFacts(status = TitleStatus.FINISHED.word))
        )
    }

    @Test
    fun `shelf choice encodes and decodes progress and lent filter`() {
        val choice = ShelfChoice(
            kind = TitleKind.MOVIE,
            look = ShelfLook.LIST,
            sort = ShelfSort.RATING,
            progress = ProgressState.IN_PROGRESS,
            lentOnly = true
        )
        val encoded = choice.encode()
        val decoded = ShelfChoice.decode(TitleKind.MOVIE, encoded)

        assertEquals(ProgressState.IN_PROGRESS, decoded.progress)
        assertTrue(decoded.lentOnly)
        assertEquals(ShelfLook.LIST, decoded.look)
        assertEquals(ShelfSort.RATING, decoded.sort)
    }

    @Test
    fun `title details persist episode cast director series paired and warranty`() {
        val details = mapOf(
            TitleDetail.SEASON_EPISODE to "S02E04",
            TitleDetail.DIRECTOR to "Denis Villeneuve",
            TitleDetail.CAST to "Timothee Chalamet, Zendaya",
            TitleDetail.SERIES to "Dune #1",
            TitleDetail.PAIRED_TO to "Living Room TV",
            TitleDetail.WARRANTY to "Until 2027-11"
        )
        val movie = Title(
            kind = TitleKind.MOVIE,
            format = "bluray",
            name = "Dune",
            year = 2021,
            isTv = true,
            details = details
        )
        val dir = Files.createTempDirectory("titles-test").toFile()
        try {
            val shelf = TitleShelf(dir, DiscDevice({ "test-device" }, "Test"), { null })
            shelf.own(movie)
            val reloaded = TitleShelf(dir, DiscDevice({ "test-device" }, "Test"), { null })
            reloaded.refresh()
            val parsed = reloaded.state.value.titles.single()

            assertEquals("S02E04", parsed.details[TitleDetail.SEASON_EPISODE])
            assertEquals("Denis Villeneuve", parsed.details[TitleDetail.DIRECTOR])
            assertEquals("Timothee Chalamet, Zendaya", parsed.details[TitleDetail.CAST])
            assertEquals("Dune #1", parsed.details[TitleDetail.SERIES])
            assertEquals("Living Room TV", parsed.details[TitleDetail.PAIRED_TO])
            assertEquals("Until 2027-11", parsed.details[TitleDetail.WARRANTY])
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun `year media aggregates finished and in-progress across all media kinds`() {
        val titles = listOf(
            Title(TitleKind.MOVIE, "bluray", "Past Lives", 2023),
            Title(TitleKind.GAME, "Switch", "Hades", 2020),
            Title(TitleKind.BOOK, "paperback", "Piranesi", 2020),
            Title(TitleKind.BOARDGAME, "game", "Wingspan", 2019)
        )
        val notes = listOf(
            TitleNote(
                titles[0].named,
                TitleNote.What.STATUS,
                TitleStatus.FINISHED.word,
                "2026-02-10"
            ),
            TitleNote(
                titles[1].named,
                TitleNote.What.STATUS,
                TitleStatus.STARTED.word,
                "2026-03-01"
            ),
            TitleNote(
                titles[2].named,
                TitleNote.What.STATUS,
                TitleStatus.FINISHED.word,
                "2026-04-15"
            ),
            TitleNote(
                titles[3].named,
                TitleNote.What.STATUS,
                TitleStatus.FINISHED.word,
                "2026-05-01"
            )
        )
        val state = TitleShelf.State(titles = titles, notes = notes)
        val media = YearMedia(CollectionStats.of(state))

        assertTrue(2026 in media.years)
        assertEquals(3, media.finishedIn(2026).size)
        assertEquals(1, media.inProgressIn(2026).size)
    }
}
