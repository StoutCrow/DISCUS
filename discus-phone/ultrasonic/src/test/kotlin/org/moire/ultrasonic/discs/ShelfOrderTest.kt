/*
 * ShelfOrderTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import org.junit.Assert.assertEquals
import org.junit.Test

class ShelfOrderTest {
    private val shelf = listOf("Amber" to 1994, "Blue" to 1987, "Coal" to 1991, "Dune" to null)

    @Test
    fun `decades come oldest first, and those without a year last`() = assertEquals(
        listOf(
            "1980s" to listOf("Blue"),
            "1990s" to listOf("Coal", "Amber"),
            "none" to listOf("Dune")
        ),
        ShelfOrder.byYear(shelf, "none", { "${it}s" }) { it.second }
            .map { (heading, things) -> heading to things.map { it.first } }
    )

    @Test
    fun `a group is the same in capitals, and no group comes last`() = assertEquals(
        listOf("Jazz" to listOf(2, 4), "Rock" to listOf(3), "none" to listOf(1)),
        ShelfOrder.byGroup(listOf(1, 2, 3, 4), "none") {
            mapOf(2 to "Jazz", 3 to " Rock", 4 to "jazz ")[it]
        }
    )

    @Test
    fun `the most comes first, and nothing has its own heading`() {
        assertEquals(
            listOf(null to listOf(9L, 4L), "none" to listOf(0L)),
            ShelfOrder.ranked(listOf(4L, 0L, 9L), "none") { it }
        )
        assertEquals(
            listOf("none" to listOf(0L)),
            ShelfOrder.ranked(listOf(0L), "none") { it }
        )
    }

    @Test
    fun `a choice is the same after it was kept, and one that is not known falls away`() {
        val choice = ShelfChoice(
            TitleKind.GAME,
            DiscFormat.TAPE,
            ShelfLook.SPINES,
            ShelfSort.PLAYED,
            ShelfShow.WISHES
        )
        val movies = ShelfChoice(TitleKind.MOVIE, sort = ShelfSort.YEAR)
        val saved = ShelfChoice.with(ShelfChoice.with("", choice), movies)
        assertEquals(choice, ShelfChoice.decode(TitleKind.GAME, saved))
        assertEquals(movies, ShelfChoice.decode(TitleKind.MOVIE, saved))
        assertEquals(ShelfChoice(), ShelfChoice.decode(null, saved))
        assertEquals(ShelfChoice(), ShelfChoice.decode(null, "MUSIC,HOLOGRAM"))
        // Kept for games, but the shelf of music has no play time.
        assertEquals(ShelfSort.NAME, choice.copy(kind = null).order)
        assertEquals(ShelfLook.FRONTS, choice.seen)
    }
}
