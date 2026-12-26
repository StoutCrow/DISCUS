/*
 * LaterKindsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

/** Books and other shelves, as Disctop writes them: not shown here yet, and never lost. */
@RunWith(RobolectricTestRunner::class)
class LaterKindsTest {
    private val titles = """
{"type":"discus-titles","version":1,"device":"11111111-2222-3333-4444-555555555555","name":"PC"}
{"kind":"book","format":"paperback","title":"Dune","by":"Frank Herbert","year":1965,"barcode":"9780441172719","pages":535,"cover":11481354,"addedAt":1798070400000,"changedAt":1798070400000}
{"kind":"book","format":"audiobook","title":"Dune","by":"Frank Herbert","year":1965,"addedAt":1798070401000,"changedAt":1798070401000}
{"kind":"book","comic":true,"format":"paperback","title":"Saga, volume 1","by":"Brian K. Vaughan, Fiona Staples","year":2012,"addedAt":1798070402000,"changedAt":1798070402000}
{"kind":"boardgame","format":"game","title":"Catan","by":"Kosmos","year":1995,"addedAt":1798070403000,"changedAt":1798070403000}
{"kind":"console","format":"handheld","title":"Game Boy Color","by":"Nintendo","year":1998,"count":2,"addedAt":1798070404000,"changedAt":1798070404000}
{"kind":"card","format":"Pokémon","title":"Charizard, Base Set 4/102","year":1999,"addedAt":1798070405000,"changedAt":1798070405000}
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

    private fun <T : SharedLine> check(file: LineFile<T>, text: String) {
        val content = requireNotNull(file.content(text))
        assertEquals(emptyList<T>(), content.known)
        assertEquals(text.lines().drop(1), content.odd)
    }

    @Test
    fun `things of other kinds are kept as they are`() = check(TitleFile.TITLES, titles)

    @Test
    fun `facts about them are kept as they are`() = check(TitleFile.NOTES, notes)

    @Test
    fun `a movie kept as a file has a name for its format`() {
        assertEquals("Digital", TitleKind.MOVIE.formats["digital"])
    }
}
