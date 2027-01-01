package org.moire.ultrasonic.tv

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class TvShelfSourceTest {
    private fun file(vararg lines: String) =
        (listOf("""{"type":"x","version":1,"device":"d"}""") + lines).joinToString("\n")

    @Test
    fun `the last change counts, with its status and loan`() {
        val answer = JSONObject()
            .put(
                "titles",
                JSONArray()
                    .put(
                        file(
                            """{"kind":"movie","format":"dvd","title":"Fargo","year":1996,"changedAt":1}""",
                            """{"kind":"book","format":"ebook","title":"Dune","by":"Herbert","changedAt":1}"""
                        )
                    )
                    .put(file("""{"kind":"book","format":"ebook","title":"Dune","changedAt":2,"removed":true}"""))
            )
            .put("notes", JSONArray().put(file("""{"kind":"movie","title":"FARGO","what":"status","value":"finished"}""")))
            .put(
                "belongings",
                JSONArray().put(file("""{"kind":"movie","format":"dvd","title":"Fargo","what":"loan","who":"Sam"}"""))
            )
            .put(
                "discs",
                JSONArray().put(
                    file("""{"format":"record","artist":"Pink Floyd","album":"Animals","changedAt":1798380000000}""")
                )
            )
            .toString()

        val (disc, item) = parseShelves(answer)

        assertEquals("Animals", disc.title)
        assertEquals("Pink Floyd \u00b7 Record", disc.cardSubtitle())
        // finished, with no date: not one of this year's
        assertEquals(0, item.finishedYear)

        assertEquals("Fargo", item.title)
        assertEquals("DVD", item.format)
        assertEquals(ShelfProgress.FINISHED, item.progress)
        assertEquals("Sam", item.lentTo)
        assertTrue(parseShelves("not it").isEmpty())
    }

    @Test
    fun `the shelves are beside the music server`() {
        assertEquals("https://x:8443/discus/shelves", shelvesAddress("https://x:8443/music/"))
    }
}
