/*
 * AudioBooksTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.air

import java.time.LocalDate
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleNote
import org.moire.ultrasonic.discs.TitleShelf
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@RunWith(RobolectricTestRunner::class)
class AudioBooksTest {
    @get:Rule
    val folder = TemporaryFolder()

    @Test
    fun `files are put together as books`() {
        fun file(path: String, name: String) =
            AudioFile(path.split('/').filter { it.isNotEmpty() }, name, "$path/$name", "1")
        val tags = mapOf(
            "Dune/CD 2/01.mp3" to AudioTags(track = 1, seconds = 30),
            "Dune/CD 1/b.mp3" to AudioTags("Dune", "Frank Herbert", track = 1, seconds = 10),
            "Dune/CD 1/a.mp3" to AudioTags(track = 2, seconds = 20)
        )
        val books = AudioBooks.booksIn(
            listOf(
                file("Dune/CD 2", "01.mp3"),
                file("Dune/CD 1", "a.mp3"),
                file("Dune/CD 1", "b.mp3"),
                file("Series", "One.m4b"),
                file("Series", "Two.M4B"),
                file("", "loose.mp3")
            )
        ) { tags[it.uri] ?: AudioTags() }
        assertEquals(listOf("Dune", "loose", "One", "Two"), books.map { it.title })
        val dune = books[0]
        assertEquals("Frank Herbert", dune.by)
        assertEquals(listOf(10, 20, 30), dune.parts.map { it.seconds })
        assertEquals(1 to 5, dune.at(15))
        assertEquals(2 to 30, dune.at(999))
        assertEquals(30, dune.startOf(2))
    }

    @Test
    fun `the place goes to the other devices, and theirs counts when it is later`() {
        val shelf = TitleShelf(folder.newFolder(), DiscDevice({ "a" }, "Phone"), { null })
        shelf.own(Title(TitleKind.BOOK, "paperback", "Dune", 1965))
        var now = 1000L
        val books = AudioBooks(RuntimeEnvironment.getApplication(), folder.root, shelf) { now }
        val dune = AudioBook("Dune", "Dune", null, listOf(AudioBook.Part("a", 7200)))
        fun facts() = shelf.state.value.book.factsOf(dune.named.copy(year = 1965))
        books.say(dune, 600)
        assertEquals("started", facts().status)
        assertEquals("600" to 7200, facts().place?.value to facts().place?.of)
        // Said just now by the clock of the shelf, which is far ahead of this one.
        assertEquals(600, books.placeOf(dune))
        now = System.currentTimeMillis() + 60_000
        books.keep(dune, 900, speed = 1.5f)
        assertEquals(900, books.placeOf(dune))
        assertEquals(1.5f, books.speedOf(dune))
        books.finish(dune, LocalDate.of(2026, 12, 26))
        assertEquals("finished" to "2026-12-26", facts().status to facts().date)
        assertNull(facts().place)
        assertEquals(0, books.placeOf(dune))
        assertTrue(shelf.state.value.notes.any { it.what == TitleNote.What.LISTENED && it.removed })
    }

    @Test
    fun `another reading has its words elsewhere`() {
        assertTrue(AudioBooks.isSameReading(7200, 7255))
        assertFalse(AudioBooks.isSameReading(7200, 7300))
        assertTrue(AudioBooks.isSameReading(72000, 72700))
        assertFalse(AudioBooks.isSameReading(72000, null))
    }
}
