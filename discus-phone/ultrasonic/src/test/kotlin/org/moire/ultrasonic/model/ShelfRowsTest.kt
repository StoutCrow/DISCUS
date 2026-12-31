/*
 * ShelfRowsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.content.res.Resources
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.DiscItem
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.adapters.ShelfControls
import org.moire.ultrasonic.adapters.ShelfFront
import org.moire.ultrasonic.adapters.ShelfHeading
import org.moire.ultrasonic.adapters.TitleRow
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.discs.Posters
import org.moire.ultrasonic.discs.ShelfChoice
import org.moire.ultrasonic.discs.ShelfExtras
import org.moire.ultrasonic.discs.ShelfLook
import org.moire.ultrasonic.discs.ShelfPart
import org.moire.ultrasonic.discs.ShelfShow
import org.moire.ultrasonic.discs.ShelfSort
import org.moire.ultrasonic.discs.SteamGame
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleNote
import org.moire.ultrasonic.discs.TitleShelf
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.service.LibraryAlbums
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@RunWith(RobolectricTestRunner::class)
class ShelfRowsTest {
    /** The tests are built without the words of the app. */
    private class Words(real: Resources) :
        @Suppress("DEPRECATION")
        Resources(real.assets, real.displayMetrics, real.configuration) {
        override fun getText(id: Int): CharSequence = when (id) {
            R.string.shelf_no_genre, R.string.shelf_not_played -> "none"
            R.string.shelf_disc_and_steam -> "%1\$s and %2\$d on Steam"
            else -> "word"
        }

        override fun getQuantityText(id: Int, quantity: Int): CharSequence = "%d"
    }

    private val rows =
        ShelfRows(Words(RuntimeEnvironment.getApplication().resources)) { true }
    private val library = LibraryAlbums.All(
        listOf(
            album("Dawn", 1991, "Jazz"),
            album("Birch", 1985, "Rock"),
            album("Coast", 0, null)
        ),
        isWhole = true
    )
    private val shelf = DiscShelf.State(
        owned = listOf(
            Disc(DiscFormat.CD, "Ann", "Birch"),
            Disc(DiscFormat.TAPE, "Ann", "Birch"),
            Disc(DiscFormat.RECORD, "Ann", "Alone")
        ),
        wanted = listOf(Disc(DiscFormat.CD, "Ann", "Dawn"))
    )

    private fun album(name: String, year: Int, genre: String?) =
        Album(id = name, title = name, artist = "Ann", year = year, genre = genre)

    private fun music(choice: ShelfChoice, albums: LibraryAlbums.All? = library) =
        rows.music(shelf, albums, choice.copy(look = ShelfLook.LIST))

    private fun List<Identifiable>.discs() = filterIsInstance<DiscItem>()
        .map { it.name to it.disc.format }

    @Test
    fun `all albums stand there, each in the formats that are owned`() {
        val shown = music(ShelfChoice())
        assertEquals(
            listOf(
                "Alone" to DiscFormat.RECORD,
                "Birch" to DiscFormat.CD,
                "Birch" to DiscFormat.TAPE,
                "Coast" to DiscFormat.RECORD,
                "Dawn" to DiscFormat.RECORD
            ),
            shown.discs().sortedWith(compareBy({ it.first }, { it.second }))
        )
        assertTrue(shown.filterIsInstance<DiscItem>().single { it.name == "Alone" }.isMissing)
        assertEquals(shown.size, shown.distinctBy { it.longId }.size)
    }

    @Test
    fun `in one format every album has it, but only discs of it that are owned are added`() {
        assertEquals(
            listOf("Birch", "Coast", "Dawn").map { it to DiscFormat.CD },
            music(ShelfChoice(format = DiscFormat.CD)).discs()
        )
    }

    @Test
    fun `only mine and the wish list`() {
        assertEquals(
            listOf("Birch" to DiscFormat.CD),
            music(ShelfChoice(format = DiscFormat.CD, show = ShelfShow.MINE)).discs()
        )
        assertEquals(
            listOf("Dawn" to DiscFormat.CD),
            music(ShelfChoice(show = ShelfShow.WISHES)).discs()
        )
    }

    @Test
    fun `nothing is called missing before all albums are there`() {
        val part = LibraryAlbums.All(library.albums, isWhole = false)
        listOf(null, part).forEach { albums ->
            assertFalse(
                music(ShelfChoice(), albums).filterIsInstance<DiscItem>().any {
                    it.isMissing
                }
            )
        }
    }

    @Test
    fun `by genre each has a heading`() = assertEquals(
        listOf("Jazz", "Rock", "none"),
        music(ShelfChoice(sort = ShelfSort.GROUP)).filterIsInstance<ShelfHeading>().map { it.text }
    )

    @Test
    fun `consoles and technology stand together, with photos and without stars`() {
        val photo = "0123456789abcdef0123456789abcdef.jpg"
        val console = Title(TitleKind.CONSOLE, "console", "Cube", photo = photo)
        val state = TitleShelf.State(
            titles = listOf(console, Title(TitleKind.TECH, "phone", "Brick")),
            notes = listOf(TitleNote(console.named, TitleNote.What.RATING, "8"))
        )
        val rows = ShelfRows(
            Words(RuntimeEnvironment.getApplication().resources),
            { ShelfExtras(photos = mapOf(photo to "here")) }
        ) { true }
        val shown = rows.titles(
            TitleKind.TECH,
            state,
            Posters.State(),
            ShelfChoice(TitleKind.TECH, sort = ShelfSort.RATING, look = ShelfLook.LIST)
        ).filterIsInstance<TitleRow.Owned>()
        assertEquals(listOf("Brick" to null, "Cube" to "here"), shown.map { it.name to it.poster })
        assertEquals(
            "Console",
            shown[1].about(Words(RuntimeEnvironment.getApplication().resources))
        )
    }

    @Test
    fun `games of discs and of Steam stand together until one is picked`() {
        val state = TitleShelf.State(
            titles = listOf(Title(TitleKind.GAME, "Switch", "Kite")),
            steam = listOf(SteamGame(7, "Lamp", 90))
        )
        fun shown(choice: ShelfChoice) =
            rows.titles(TitleKind.GAME, state, Posters.State(isRead = true), choice)

        val all = shown(ShelfChoice(TitleKind.GAME, sort = ShelfSort.PLAYED))
        assertTrue((all[0] as ShelfControls).hasParts)
        assertTrue("1 on Steam" in (all[1] as Section).details)
        assertEquals(
            listOf("Lamp", "none", "Kite"),
            all.drop(2).map { (it as? ShelfFront)?.thing?.name ?: (it as ShelfHeading).text }
        )
        val steam = shown(ShelfChoice(TitleKind.GAME, part = ShelfPart.SECOND)).drop(2).single()
        assertTrue((steam as ShelfFront).thing is TitleRow.Steam)
    }
}
