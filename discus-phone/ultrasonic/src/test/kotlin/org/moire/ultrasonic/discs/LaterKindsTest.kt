/*
 * LaterKindsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.time.LocalDate
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Books and other shelves, as Disctop writes them: not shown here yet, and never lost. */
@RunWith(RobolectricTestRunner::class)
class LaterKindsTest {
    @get:Rule
    val folder = TemporaryFolder()

    private val titles = """
{"type":"discus-titles","version":1,"device":"11111111-2222-3333-4444-555555555555","name":"PC"}
{"kind":"book","format":"paperback","title":"Dune","by":"Frank Herbert","year":1965,"barcode":"9780441172719","pages":535,"cover":11481354,"addedAt":1798070400000,"changedAt":1798070400000}
{"kind":"book","format":"audiobook","title":"Dune","by":"Frank Herbert","year":1965,"addedAt":1798070401000,"changedAt":1798070401000}
{"kind":"book","comic":true,"format":"paperback","title":"Saga, volume 1","by":"Brian K. Vaughan, Fiona Staples","year":2012,"addedAt":1798070402000,"changedAt":1798070402000}
{"kind":"boardgame","format":"game","title":"Catan","by":"Kosmos","year":1995,"addedAt":1798070403000,"changedAt":1798070403000}
{"kind":"console","format":"handheld","title":"Game Boy Color","by":"Nintendo","year":1998,"count":2,"addedAt":1798070404000,"changedAt":1798070404000}
{"kind":"card","format":"Pokémon","title":"Charizard, Base Set 4/102","year":1999,"addedAt":1798070405000,"changedAt":1798070405000}
{"kind":"tech","format":"phone","title":"Model T5","by":"Example","year":2009,"storage":"8 GB","battery":"83%","condition":"Scratched back","model":"T5-1","color":"Blue","platform":"Some Store","edition":"Slim","place":"5","note":"Two\nlines","photo":"0123456789abcdef0123456789abcdef.jpg","addedAt":1798070408000,"changedAt":1798070408000}
{"kind":"item","format":"Stamps","title":"1990","addedAt":1798070406000,"changedAt":1798070406000}
{"kind":"item","format":"Coins","title":"1990","addedAt":1798070407000,"changedAt":1798070407000}
    """.trim()
    private val notes = """
{"type":"discus-title-notes","version":1,"device":"11111111-2222-3333-4444-555555555555","name":"PC"}
{"kind":"book","title":"Dune","year":1965,"what":"rating","value":10,"changedAt":1798070400000}
{"kind":"book","title":"Dune","year":1965,"what":"status","value":"started","date":"2026-12-20","changedAt":1798070401000}
{"kind":"book","title":"Dune","year":1965,"what":"progress","value":120,"of":535,"changedAt":1798070402000}
{"kind":"book","title":"Dune","year":1965,"what":"listened","value":7260,"of":75720,"changedAt":1798070403000}
{"kind":"book","title":"Saga, volume 1","year":2012,"what":"progress","unit":"percent","value":40,"changedAt":1798070404000}
{"kind":"boardgame","title":"Catan","year":1995,"what":"status","value":"finished","changedAt":1798070405000}
{"kind":"item","format":"Stamps","title":"1990","what":"rating","value":8,"changedAt":1798070406000}
    """.trim()

    @Test
    fun `things of the other shelves are read and written as they were`() {
        val all = requireNotNull(TitleFile.TITLES.content(titles))
        assertEquals(emptyList<String>(), all.odd)
        titles.lines().drop(1).zip(all.known).forEach { (line, title) ->
            val (then, anew) = JSONObject(line) to JSONObject(written(title))
            assertEquals(then.keys().asSequence().toSet(), anew.keys().asSequence().toSet())
            then.keys().forEach { assertEquals(then[it].toString(), anew[it].toString()) }
        }
        val saga = all.known.single { it.isComic }
        assertEquals("Brian K. Vaughan, Fiona Staples", saga.by)
        assertEquals(2, all.known.single { it.kind == TitleKind.CONSOLE }.count)
        assertEquals("item|coins|1990|", all.known.last().key)
    }

    /** Anew, as one that was typed here. */
    private fun written(title: Title) = TitleFile.TITLES.written(title.copy(line = null))

    @Test
    fun `facts about them are read and written as they were`() {
        val all = requireNotNull(TitleFile.NOTES.content(notes))
        assertEquals(emptyList<String>(), all.odd)
        notes.lines().drop(1).zip(all.known).forEach { (line, note) ->
            val anew = JSONObject(TitleFile.NOTES.written(note.copy(line = null)))
            val then = JSONObject(line)
            assertEquals(then.keys().asSequence().toSet(), anew.keys().asSequence().toSet())
            then.keys().forEach { assertEquals(then[it].toString(), anew[it].toString()) }
        }
        val book = TitleBook(
            requireNotNull(TitleFile.TITLES.content(titles)).known,
            emptyList(),
            all.known
        )
        assertEquals(8, book.factsOf(Named(TitleKind.ITEM, "1990", null, "stamps")).rating)
        assertEquals(null, book.factsOf(Named(TitleKind.ITEM, "1990", null, "Coins")).rating)
        // Listening came last.
        val place = book.factsOf(Named(TitleKind.BOOK, "Dune", 1965)).place
        assertEquals(TitleNote.What.LISTENED to 75720, place?.what to place?.of)
    }

    @Test
    fun `a book that is begun is being read, and a collection takes its facts along`() {
        val shelf = TitleShelf(folder.root, DiscDevice({ "device" }, "Phone"), { null })
        val book = Title(TitleKind.BOOK, "paperback", "Dune", 1965)
        val stamp = Title(TitleKind.ITEM, "Stamps", "1990", cover = null)
        shelf.own(book)
        shelf.own(stamp)
        val page = TitleNote(book.named, TitleNote.What.PROGRESS, "120", of = 535)
        shelf.reach(page, LocalDate.of(2026, 12, 20))
        val facts = shelf.state.value.book.factsOf(book.named)
        assertEquals("started" to "2026-12-20", facts.status to facts.date)
        assertEquals("120", facts.place?.value)
        shelf.say(TitleNote(stamp.named, TitleNote.What.RATING, "8"), true)
        shelf.rename("Stamps", "Old stamps")
        val now = shelf.state.value.titles.single { it.kind == TitleKind.ITEM }
        assertEquals("Old stamps", now.format)
        assertEquals(8, shelf.state.value.book.factsOf(now.named).rating)
        assertEquals(null, shelf.state.value.book.factsOf(stamp.named).rating)
    }

    @Test
    fun `what is known of a device is kept, and can be cleared`() {
        val shelf = TitleShelf(folder.root, DiscDevice({ "device" }, "Phone"), { null })
        val player = Title(TitleKind.TECH, "player", "Model P1", 2006)
        val (storage, battery) = TitleDetail.STORAGE to TitleDetail.BATTERY
        shelf.own(player.copy(details = mapOf(storage to "30 GB", battery to "holds an hour")))
        shelf.own(player.copy(details = mapOf(TitleDetail.CONDITION to "Like new")))
        val kept = shelf.state.value.titles.single()
        assertEquals(
            mapOf(
                storage to "30 GB",
                battery to "holds an hour",
                TitleDetail.CONDITION to "Like new"
            ),
            kept.details
        )
        shelf.correct(kept, kept.copy(details = kept.details - battery))
        val now = shelf.state.value.titles.single()
        assertEquals("30 GB" to null, now.details[storage] to now.details[battery])
    }

    @Test
    fun `a thing that gets another name keeps what this version does not know`() {
        val line = """{"kind":"tech","format":"player","title":"P1","wikidata":"Q1","later":7,""" +
            """"note":"Mine","addedAt":1,"changedAt":1}"""
        val shelf = TitleShelf(folder.root, DiscDevice({ "device" }, "Phone"), { null })
        shelf.bring(listOf(requireNotNull(TitleFile.TITLES.one(line))), emptyList())
        val old = shelf.state.value.titles.single()
        shelf.correct(old, old.copy(name = "P2"))
        val now = JSONObject(requireNotNull(shelf.state.value.titles.single().line))
        assertEquals("P2" to "Mine", now.getString("title") to now.getString("note"))
        assertEquals(7 to false, now.getInt("later") to now.has("wikidata"))
    }

    @Test
    fun `consoles and technology are one shelf and stay two kinds`() {
        assertEquals(TitleKind.TECH, TitleKind.CONSOLE.shelf)
        assertEquals(TitleKind.CONSOLE, TitleKind.TECH.withFormat("handheld"))
        assertEquals(TitleKind.TECH, TitleKind.CONSOLE.withFormat("tablet"))
        assertEquals(TitleKind.GAME, TitleKind.GAME.withFormat("console"))
        assertEquals(
            "Console" to "Phone",
            TitleKind.TECH.shelfFormats.let {
                it["console"] to
                    it["phone"]
            }
        )
        assertEquals("Epic Games", Title(TitleKind.GAME, "Epic Games", "Kite").formatName)
    }

    @Test
    fun `an old number of a book becomes the new one`() {
        assertEquals("9780441172719", Isbn.cleaned("0-441-17271-7"))
        assertEquals("9780441172719", Isbn.cleaned("978044117271951299"))
        assertEquals("9780804429573", Isbn.cleaned("080442957X"))
        assertEquals("761941200019", Isbn.cleaned("761941200019"))
    }

    @Test
    fun `books are found with what is known of them`() {
        val found = OpenLibrary.booksIn(
            """{"docs":[{"title":"Dune","author_name":["Frank Herbert"],"first_publish_year":1965,
                "cover_i":11481354,"number_of_pages_median":592},{"title":"Bare"}]}"""
        )
        assertEquals(
            listOf(
                OpenLibrary.Book("Dune", "Frank Herbert", 1965, 11481354, 592),
                OpenLibrary.Book("Bare", null, null, null, null)
            ),
            found
        )
    }

    @Test
    fun `a movie kept as a file has a name for its format`() {
        assertEquals("Digital", TitleKind.MOVIE.formats["digital"])
    }
}
