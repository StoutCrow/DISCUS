/*
 * TvShelvesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class TvShelvesTest {
    private lateinit var store: TvShelfStore

    @Before
    fun setUp() {
        bootstrapTestUApp()
        val context = ApplicationProvider.getApplicationContext<Context>()
        context.getSharedPreferences(
            "tv_shelves_prefs",
            Context.MODE_PRIVATE
        ).edit().clear().commit()
        store = TvShelfStore(context, ::sampleCatalog)
    }

    @Test
    fun `shelves are empty until something real fills them`() {
        val context = ApplicationProvider.getApplicationContext<Context>()
        val empty = TvShelfStore(context)
        TvShelfKind.entries.forEach { empty.itemsFor(it) shouldBeEqualTo emptyList() }
        empty.yearInMedia().totalItems shouldBeEqualTo 0
    }

    @Test
    fun `progress states use Not started, In progress, and Finished`() {
        ShelfProgress.NOT_STARTED.label shouldBeEqualTo "Not started"
        ShelfProgress.IN_PROGRESS.label shouldBeEqualTo "In progress"
        ShelfProgress.FINISHED.label shouldBeEqualTo "Finished"

        ShelfProgress.parse("started") shouldBeEqualTo ShelfProgress.IN_PROGRESS
        ShelfProgress.parse("finished") shouldBeEqualTo ShelfProgress.FINISHED
        ShelfProgress.parse("unknown") shouldBeEqualTo ShelfProgress.NOT_STARTED
    }

    @Test
    fun `3-state progress filter and quick-status updates persist across reads`() {
        val initialHeat = store.itemsFor(TvShelfKind.MOVIES_TV, ShelfProgressFilter.NOT_STARTED)
            .first { it.id == "mov_heat" }
        initialHeat.progress shouldBeEqualTo ShelfProgress.NOT_STARTED

        store.setProgress("mov_heat", ShelfProgress.IN_PROGRESS)
        store.itemsFor(TvShelfKind.MOVIES_TV, ShelfProgressFilter.IN_PROGRESS)
            .any { it.id == "mov_heat" }.shouldBeTrue()
        store.itemsFor(TvShelfKind.MOVIES_TV, ShelfProgressFilter.NOT_STARTED)
            .any { it.id == "mov_heat" }.shouldBeFalse()

        store.setProgress("mov_heat", ShelfProgress.FINISHED, year = 2026)
        val finished = store.itemsFor(TvShelfKind.MOVIES_TV, ShelfProgressFilter.FINISHED)
            .first { it.id == "mov_heat" }
        finished.progress shouldBeEqualTo ShelfProgress.FINISHED
        finished.finishedYear shouldBeEqualTo 2026
    }

    @Test
    fun `surfaces Movies TV episode tag and director cast`() {
        val andor = store.itemsFor(TvShelfKind.MOVIES_TV).first { it.id == "mov_andor_s2" }
        andor.seasonEpisodeTag() shouldBeEqualTo "S02E04"
        val details = andor.detailLines().joinToString("\n")
        details.contains("Episode: S02E04").shouldBeTrue()
        details.contains("Director: Ariel Kleiman").shouldBeTrue()
        details.contains("Cast: Diego Luna").shouldBeTrue()
    }

    @Test
    fun `surfaces unified playtime breakdown, book progress, devices, and lending badges`() {
        val eldenRing = store.itemsFor(TvShelfKind.GAMES).first { it.id == "game_elden_ring" }
        eldenRing.playtimeBreakdown() shouldBeEqualTo "110h total (PC 20h · Console 90h)"

        val duneBook = store.itemsFor(TvShelfKind.BOOKS_COMICS).first { it.id == "book_dune" }
        duneBook.bookProgressText() shouldBeEqualTo "p. 142/320 (44%) · Dune Chronicles #2 of 6"

        val deck = store.itemsFor(TvShelfKind.DEVICES).first { it.id == "dev_steam_deck" }
        deck.deviceConnectionText() shouldBeEqualTo
            "Paired: 8BitDo Pro 2 · Connected to: Disctop PC"
        deck.deviceHealthText() shouldBeEqualTo "Battery: 88% (96% Good) · Warranty: 2026-11"

        val lentMovie = store.itemsFor(TvShelfKind.MOVIES_TV).first { it.id == "mov_dune_2" }
        lentMovie.lendingBadge() shouldBeEqualTo "Lent to Alex"
    }

    @Test
    fun `computes unified Year in Media stats across all shelves`() {
        val stats = store.yearInMedia(TvShelfItem.currentYear())
        stats.finishedCount shouldBeEqualTo 4
        stats.inProgressCount shouldBeEqualTo 4
        stats.notStartedCount shouldBeEqualTo 2
        stats.lentOutCount shouldBeEqualTo 3
        stats.deviceCount shouldBeEqualTo 2
        stats.boardGamePlays shouldBeEqualTo 16
        stats.gamesPlayedMinutes shouldBeEqualTo 9045
        stats.summaryLines().size shouldBeEqualTo 6
    }
}

/** Things only this test owns. */
@Suppress("LongMethod")
private fun sampleCatalog(): List<TvShelfItem> {
    val year = TvShelfItem.currentYear()
    return listOf(
        TvShelfItem(
            id = "mov_andor_s2",
            kind = TvShelfKind.MOVIES_TV,
            title = "Andor",
            format = "4K Blu-ray",
            year = 2025,
            progress = ShelfProgress.IN_PROGRESS,
            isTv = true,
            season = 2,
            episode = 4,
            director = "Ariel Kleiman",
            cast = listOf("Diego Luna", "Stellan Skarsgard", "Genevieve O'Reilly"),
            runtimeMinutes = 52
        ),
        TvShelfItem(
            id = "mov_dune_2",
            kind = TvShelfKind.MOVIES_TV,
            title = "Dune: Part Two",
            format = "4K Blu-ray",
            year = 2024,
            progress = ShelfProgress.FINISHED,
            finishedYear = year,
            director = "Denis Villeneuve",
            cast = listOf("Timothee Chalamet", "Zendaya", "Rebecca Ferguson"),
            runtimeMinutes = 166,
            lentTo = "Alex"
        ),
        TvShelfItem(
            id = "mov_heat",
            kind = TvShelfKind.MOVIES_TV,
            title = "Heat",
            format = "Blu-ray",
            year = 1995,
            progress = ShelfProgress.NOT_STARTED,
            director = "Michael Mann",
            cast = listOf("Al Pacino", "Robert De Niro", "Val Kilmer"),
            runtimeMinutes = 170
        ),
        TvShelfItem(
            id = "game_balatro",
            kind = TvShelfKind.GAMES,
            title = "Balatro",
            format = "Switch / PC",
            year = 2024,
            progress = ShelfProgress.IN_PROGRESS,
            steamMinutes = 1440,
            handheldMinutes = 960
        ),
        TvShelfItem(
            id = "game_elden_ring",
            kind = TvShelfKind.GAMES,
            title = "Elden Ring",
            format = "PlayStation 5",
            year = 2022,
            progress = ShelfProgress.FINISHED,
            finishedYear = year,
            consoleMinutes = 5400,
            steamMinutes = 1200
        ),
        TvShelfItem(
            id = "game_outer_wilds",
            kind = TvShelfKind.GAMES,
            title = "Outer Wilds",
            format = "PC",
            year = 2019,
            progress = ShelfProgress.NOT_STARTED,
            steamMinutes = 45,
            lentTo = "Sam"
        ),
        TvShelfItem(
            id = "book_dune",
            kind = TvShelfKind.BOOKS_COMICS,
            title = "Dune Messiah",
            format = "Hardcover",
            year = 1969,
            progress = ShelfProgress.IN_PROGRESS,
            author = "Frank Herbert",
            currentPage = 142,
            totalPages = 320,
            seriesName = "Dune Chronicles",
            seriesIndex = 2,
            seriesTotal = 6
        ),
        TvShelfItem(
            id = "book_saga_1",
            kind = TvShelfKind.BOOKS_COMICS,
            title = "Saga Vol. 1",
            format = "Trade Paperback",
            year = 2012,
            progress = ShelfProgress.FINISHED,
            finishedYear = year,
            author = "Brian K. Vaughan",
            currentPage = 160,
            totalPages = 160,
            seriesName = "Saga",
            seriesIndex = 1,
            seriesTotal = 11,
            isComic = true,
            lentTo = "Maya"
        ),
        TvShelfItem(
            id = "bg_wingspan",
            kind = TvShelfKind.BOARD_GAMES,
            title = "Wingspan",
            format = "Board Game",
            year = 2019,
            progress = ShelfProgress.FINISHED,
            finishedYear = year,
            designer = "Elizabeth Hargrave",
            players = "1-5",
            playtimeMinutes = 60,
            playCount = 12
        ),
        TvShelfItem(
            id = "bg_root",
            kind = TvShelfKind.BOARD_GAMES,
            title = "Root",
            format = "Board Game",
            year = 2018,
            progress = ShelfProgress.IN_PROGRESS,
            designer = "Cole Wehrle",
            players = "2-4",
            playtimeMinutes = 90,
            playCount = 4
        ),
        TvShelfItem(
            id = "dev_tcl_tv",
            kind = TvShelfKind.DEVICES,
            title = "TCL Google TV",
            format = "TV",
            year = 2025,
            model = "55QM751G",
            pairedTo = "Disctop PC",
            connectedTo = "Home Wi-Fi",
            warrantyUntil = "2027-08"
        ),
        TvShelfItem(
            id = "dev_steam_deck",
            kind = TvShelfKind.DEVICES,
            title = "Steam Deck OLED",
            format = "Handheld",
            year = 2024,
            model = "512GB OLED",
            pairedTo = "8BitDo Pro 2",
            connectedTo = "Disctop PC",
            batteryPercent = 88,
            batteryHealth = "96% Good",
            warrantyUntil = "2026-11"
        )
    )
}
