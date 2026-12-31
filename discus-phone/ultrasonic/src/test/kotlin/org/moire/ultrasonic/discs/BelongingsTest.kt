/*
 * BelongingsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.discs

import android.content.res.Resources
import java.time.LocalDate
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment

@RunWith(RobolectricTestRunner::class)
class BelongingsTest {
    @get:Rule
    val folder = TemporaryFolder()

    /** The sample of Disctop, in which everything is made up. */
    private val sample = """
{"type":"discus-belongings","version":1,"device":"11111111-2222-3333-4444-555555555555","name":"Phone"}
{"what":"paid","kind":"disc","format":"record","artist":"Example Band","title":"Example Album","amount":"1.00","currency":"USD","date":"2000-01-01","changedAt":1798000000000}
{"what":"loan","kind":"movie","format":"bluray","title":"Example Movie","year":1999,"who":"Person A","date":"2000-01-02","due":"2000-02-02","changedAt":1798000000001}
{"what":"loan","kind":"item","format":"Example stamps","title":"Example stamp","changedAt":1798000000002,"removed":true}
    """.trim()

    @Test
    fun `loans and prices are read and written as they were`() {
        val all = requireNotNull(Belonging.FILE.content(sample))
        assertEquals(emptyList<String>(), all.odd)
        sample.lines().drop(1).zip(all.known).forEach { (line, note) ->
            val anew = JSONObject(Belonging.FILE.written(note.copy(line = null)))
            val then = JSONObject(line)
            assertEquals(then.keys().asSequence().toSet(), anew.keys().asSequence().toSet())
            then.keys().forEach { assertEquals(then[it].toString(), anew[it].toString()) }
        }
        assertEquals("disc|record|exampleband|examplealbum||paid", all.known[0].key)
        assertEquals("movie|bluray|examplemovie|1999|loan", all.known[1].key)
        assertFalse("Person" in all.known[1].toString())
    }

    private val movie = Title(TitleKind.MOVIE, "dvd", "Example Movie", 1999)
    private val loan = Belonging(Thing.of(movie), Belonging.What.LOAN, who = "Person A")
    private val price = Belonging(
        Thing.of(movie),
        Belonging.What.PAID,
        amount = "12.5".toBigDecimal(),
        currency = "USD"
    )

    @Test
    fun `a thing with another name takes its loan and price along`() {
        val notes = Belongings(folder.root, DiscDevice({ "device" }, "Phone"), { null })
        notes.note(listOf(loan, price))
        val right = movie.copy(name = "Example movie, the first", year = 1998)
        notes.move(listOf(Thing.of(movie) to Thing.of(right)))
        assertNull(notes.state.value.loan(Thing.of(movie)))
        assertEquals("Person A", notes.state.value.loan(Thing.of(right))?.who)
        // Another copy of it is not lent out.
        assertNull(notes.state.value.loan(Thing.of(right.copy(format = "bluray"))))
        notes.takeAway(requireNotNull(notes.state.value.loan(Thing.of(right))))
        assertEquals(1, notes.state.value.all.size)
        val saved = folder.root.resolve("belongings.jsonl").readText()
        // What is over names nobody any more.
        assertFalse("Person A" in saved)
    }

    /** The tests are built without the words of the app. */
    private class Words(real: Resources) :
        @Suppress("DEPRECATION")
        Resources(real.assets, real.displayMetrics, real.configuration) {
        override fun getText(id: Int): CharSequence = "word"

        override fun getQuantityText(id: Int, quantity: Int): CharSequence = "%d"
    }

    @Test
    fun `the insurance list has the prices and no borrower`() {
        val notes = Belongings.State(listOf(loan, price).associateBy { it.key })
        val disc = Disc(DiscFormat.CD, "A & B", "Album <1>")
        val list = InsuranceList(
            Words(RuntimeEnvironment.getApplication().resources),
            listOf(disc),
            listOf(movie),
            notes
        )
        val page = list.html(LocalDate.of(2026, 12, 26))
        assertEquals("12.50 USD", list.total)
        assertTrue("Album &lt;1&gt;" in page && "12.50 USD" in page)
        assertFalse("Person A" in page)
    }
}
