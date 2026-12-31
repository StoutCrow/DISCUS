package org.moire.ultrasonic.service

import java.io.FileNotFoundException
import java.io.IOException
import java.util.Date
import java.util.concurrent.TimeUnit
import kotlin.random.Random
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.overlay.PlayCount
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class FromDisctopTest {
    /** Word for word docs/made-sample.json of Disctop, whose tests check that it writes this. */
    private val sample = """{"type":"discus-made","version":1,"device":"pc-1","name":"PC",""" +
        """"transitions":[{"from":{"title":"One","artist":"Artist","album":"Album",""" +
        """"durationSec":200},"to":{"title":"Two","artist":"Artist","album":"Album",""" +
        """"durationSec":200,"trackId":"id-Two"},"outAt":180.5,"inAt":12.25,"length":6,""" +
        """"always":true}],"smartPlaylists":[{"id":"abc","name":"Forgotten","minRating":4,""" +
        """"starredOnly":false,"notPlayedMonths":3,"playedWithinMonths":0,"minPlays":0,""" +
        """"maxPlays":0,"genre":"","artist":"","yearFrom":0,"yearTo":0,""" +
        """"order":"longestUnplayed","limit":50}]}"""

    private class Folder : HistoryFolder {
        val texts = HashMap<String, String>()
        var away = false
        override val name = "sync"
        override fun files(): List<HistoryFolder.Entry> {
            if (away) throw FileNotFoundException()
            return texts.map { HistoryFolder.Entry(it.key, it.value.length.toLong(), 0) }
        }
        override fun read(file: String) = texts.getValue(file)
        override fun write(file: String, text: String, append: Boolean) =
            throw IOException("This side only reads")
    }

    private fun song(title: String, id: String = title, seconds: Int = 200) =
        Track(id = id, title = title, artist = "artist ", album = "ALBUM", duration = seconds)

    @Test
    fun `what Disctop writes is read`() {
        val made = MadeFile.parse(sample)!!
        assertEquals(12_250L, made.transitions.single().inAt)
        assertEquals(
            SmartList(
                "abc",
                "Forgotten",
                minRating = 4,
                notPlayedMonths = 3,
                maxPlays = 0,
                order = SmartOrder.LONGEST_UNPLAYED,
                limit = 50
            ),
            made.lists.single()
        )
    }

    @Test
    fun `a song is found by the server's id or by its names and length`() {
        val folder = Folder().apply { texts["made-pc-1.json"] = sample }
        val disctop = FromDisctop { folder }.apply { read() }
        assertNotNull(disctop.transition(song("One", seconds = 202), song("two")))
        assertNotNull(disctop.transition(song("One"), song("Two", id = "id-Two", seconds = 90)))
        assertNull("another version", disctop.transition(song("One", seconds = 260), song("Two")))
        assertNull("the other way round", disctop.transition(song("Two"), song("One")))
    }

    @Test
    fun `shuffle keeps the pairs that always go together`() {
        val songs = listOf(song("Two"), song("Three"), song("One"))
        val folder = Folder().apply { texts["made-pc-1.json"] = sample }
        val disctop = FromDisctop { folder }.apply { read() }
        assertEquals(mapOf(2 to 0), disctop.links(songs))
        assertTrue(disctop.links(songs.drop(1)).isEmpty())
        folder.texts["made-pc-1.json"] = sample.replace("\"always\":true", "\"always\":false")
        disctop.read()
        assertTrue(disctop.links(songs).isEmpty())
    }

    @Test
    fun `a half synced or missing file keeps what was there, a deleted one goes`() {
        val folder = Folder().apply { texts["made-pc-1.json"] = sample }
        val disctop = FromDisctop { folder }.apply { read() }
        folder.texts["made-pc-1.json"] = sample.take(300)
        folder.texts["made-pc-1.sync-conflict-1.json"] = sample
        disctop.read()
        assertEquals(1, disctop.transitions.size)
        folder.away = true
        disctop.read()
        assertEquals(1, disctop.lists.size)
        folder.away = false
        folder.texts.clear()
        disctop.read()
        assertTrue(disctop.transitions.isEmpty() && disctop.lists.isEmpty())
    }

    @Test
    fun `a transition fades out, jumps halfway and fades in`() {
        val fade = MadeFile.parse(sample)!!.transitions.single()
        assertEquals(183_500L, fade.leaveAt(200_000))
        assertEquals(15_250L, fade.enterAt)
        assertEquals(1f, fade.fadeOut(180_500, 200_000))
        assertEquals(0.5f, fade.fadeOut(182_000, 200_000), 0.01f)
        assertEquals(0f, fade.fadeOut(183_500, 200_000))
        assertEquals(0f, fade.fadeIn(15_250)!!, 0.01f)
        assertEquals(0.5f, fade.fadeIn(16_750)!!, 0.01f)
        assertNull(fade.fadeIn(18_250))
        assertNull("moved back to the start", fade.fadeIn(0))
        assertTrue(fade.isMissed(190_000, 200_000))
        assertEquals("left before it ends", 181_900L, fade.leaveAt(182_000))
    }

    @Test
    fun `a cut has no fades`() {
        val cut = MadeFile.parse(sample)!!.transitions.single().copy(length = 0)
        assertEquals(cut.outAt, cut.leaveAt(200_000))
        assertEquals(1f, cut.fadeOut(cut.outAt, 200_000))
        assertNull(cut.fadeIn(cut.enterAt))
    }

    @Test
    fun `the rules pick and order the songs as Disctop does`() {
        val now = TimeUnit.DAYS.toMillis(2_000)
        fun daysAgo(days: Long) = now - TimeUnit.DAYS.toMillis(days)
        fun rated(title: String, rating: Int, last: Long?) = song(title).apply {
            userRating = rating
            lastPlayed = last?.let(::Date)
        }
        val songs = listOf(
            rated("lately", 5, daysAgo(10)),
            rated("old", 5, daysAgo(200)),
            rated("older", 4, daysAgo(400)),
            rated("low", 3, daysAgo(400)),
            rated("never", 4, null)
        )
        val rules = SmartList("a", "a", 4, notPlayedMonths = 3, order = SmartOrder.LONGEST_UNPLAYED)
        fun fill(list: SmartList, heard: Map<String, PlayCount> = emptyMap()) =
            list.fill(songs, heard, now, Random(1)).map { it.title }

        assertEquals(listOf("never", "older", "old"), fill(rules))
        assertEquals(listOf("never", "older"), fill(rules.copy(limit = 2)))
        assertEquals(listOf("never"), fill(rules.copy(maxPlays = 0)))
        val key = trackKey(songs[1])
        val onThePc = mapOf(key to PlayCount(key, 3, daysAgo(1)))
        assertEquals("a play on the PC counts", listOf("never", "older"), fill(rules, onThePc))
    }
}
