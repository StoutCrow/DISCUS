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
        context.getSharedPreferences("tv_shelves_prefs", Context.MODE_PRIVATE).edit().clear().commit()
        store = TvShelfStore(context)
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
        deck.deviceConnectionText() shouldBeEqualTo "Paired: 8BitDo Pro 2 · Connected to: Disctop PC"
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
