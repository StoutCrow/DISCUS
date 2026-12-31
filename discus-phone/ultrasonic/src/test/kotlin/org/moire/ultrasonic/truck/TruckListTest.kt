/*
 * TruckListTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.truck

import java.io.File
import java.io.IOException
import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.DownloadState
import org.moire.ultrasonic.service.HistoryFolder
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.moire.ultrasonic.util.Settings
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

/** The rules of docs/truck-list.md in Discus Desktop, with its sample of the picks. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [28])
class TruckListTest {
    @get:Rule
    val temp = TemporaryFolder()

    private val shared = object : HistoryFolder {
        val texts = LinkedHashMap<String, String>()
        override val name = "truck"
        override fun files() = texts.map { HistoryFolder.Entry(it.key, it.value.length + 0L, 1) }
        override fun read(file: String) = texts[file] ?: throw IOException(file)
        override fun write(file: String, text: String, append: Boolean) {
            texts[file] = text
        }
    }

    /** By pick; one that is missing doesn't exist there, and null is no answer. */
    private val onServer = LinkedHashMap<String, List<String>?>()

    private val phone = object : TruckPhone {
        val files = LinkedHashMap<String, Long>()
        val own = HashSet<String>()
        val broken = HashSet<String>()
        val fetched = ArrayList<String>()
        var room = 100_000_000_000L
        var wifi = true
        var plays: String? = null

        override fun size(song: String, server: Int) = files[song]
        override fun has(track: Track) = track.id in own || track.id in files
        override fun estimate(track: Track) = SIZE
        override fun free() = room
        override fun isOnWifi() = wifi
        override fun playing() = plays
        override suspend fun fetch(track: Track, server: Int): DownloadState {
            fetched += track.id
            if (track.id in broken) return DownloadState.FAILED
            files[track.id] = SIZE
            room -= SIZE
            return DownloadState.PINNED
        }

        override suspend fun drop(song: String, server: Int) {
            files.remove(song)
            room += SIZE
        }
    }
    private var time = 1_798_100_000_000L
    private lateinit var store: TruckStore
    private lateinit var truck: TruckList

    @Before
    fun setUp() {
        bootstrapTestUApp()
        Settings.preferences.edit().clear().commit()
        shared.texts["picks-pc.jsonl"] = SAMPLE
        onServer["playlist:pl-1"] = listOf("a", "b")
        onServer["album:al-1"] = listOf("b", "c")
        open()
    }

    /** As after a new start of the app. */
    private fun open() {
        store = TruckStore(File(temp.root, "truck.json"))
        val server = TruckServer { pick, _ ->
            when {
                pick.key !in onServer -> TruckServer.Answer.Missing

                else -> onServer[pick.key]?.let { songs ->
                    TruckServer.Answer.Songs(null, songs.map { Track(id = it, title = it) })
                } ?: TruckServer.Answer.None
            }
        }
        truck = TruckList(store, server, phone, { shared }, DiscDevice({ "me" }, "A11")) { time }
    }

    private fun check(deadline: Long = Long.MAX_VALUE) =
        runBlocking { truck.check(serverId = 1, deadline = deadline) }

    private fun picks(vararg lines: String, count: Int = lines.size) {
        val header = """{"type":"discus-truck","version":1,"device":"pc","count":$count}"""
        shared.texts["picks-pc.jsonl"] = (listOf(header) + lines).joinToString("\n")
    }

    private fun pick(id: String, at: Long, more: String = "") =
        """{"kind":"playlist","id":"$id","name":"$id","addedAt":$at,"changedAt":$at$more}"""

    private val status get() = JSONObject(shared.texts.getValue("status-me.json"))

    private fun item(id: String): JSONObject? {
        val all = status.getJSONArray("items")
        return (0 until all.length()).map { all.getJSONObject(it) }
            .find { it.getString("id") == id }
    }

    @Test
    fun `fetches the picks of the sample, the oldest first, and reports`() {
        assertEquals(TruckList.State.IDLE, check())
        assertEquals(listOf("a", "b", "c"), phone.fetched)
        assertEquals("discus-truck-status", status.getString("type"))
        assertEquals("idle", status.getString("state"))
        // The song that two picks have counts once.
        assertEquals(3 * SIZE, status.getLong("totalBytes"))
        assertEquals(2 * SIZE, item("al-1")!!.getLong("bytes"))
        assertEquals(2, item("al-1")!!.getInt("ready"))
        assertEquals("The Mocks", item("al-1")!!.getString("artist"))
        assertEquals(1_798_000_100_000, item("al-1")!!.getLong("changedAt"))
        assertTrue(item("pl-9")!!.getBoolean("notFound"))
        assertNull("One that was taken off before it was here", item("al-2"))
    }

    @Test
    fun `a pick that is taken off goes, but not what another needs or the user has`() {
        phone.own += "a"
        check()
        assertEquals(listOf("b", "c"), phone.fetched)
        assertEquals(2, item("pl-1")!!.getInt("ready"))
        assertEquals(SIZE, item("pl-1")!!.getLong("bytes"))
        picks(
            pick("pl-1", 5),
            """{"kind":"album","id":"al-1","changedAt":9999999999999,"removed":true}"""
        )
        phone.plays = "c"
        check()
        assertEquals("Not while it plays", setOf("b", "c"), phone.files.keys)
        assertTrue(item("al-1") != null)
        phone.plays = null
        check()
        assertEquals(setOf("b"), phone.files.keys)
        assertNull(item("al-1"))
    }

    @Test
    fun `no answer, a lost file and a pick without a line delete nothing`() {
        check()
        onServer["playlist:pl-1"] = null
        shared.texts["picks-pc.jsonl"] = SAMPLE.lines().take(3).joinToString("\n")
        open()
        assertEquals(TruckList.State.NO_SERVER, check())
        assertEquals(setOf("a", "b", "c"), phone.files.keys)
        assertEquals(2, item("al-1")!!.getInt("ready"))
        shared.texts.remove("picks-pc.jsonl")
        onServer["playlist:pl-1"] = listOf("a", "b")
        assertEquals(TruckList.State.IDLE, check())
        picks(pick("pl-1", 1_798_000_000_000))
        onServer.remove("album:al-1")
        check()
        assertEquals(setOf("a", "b", "c"), phone.files.keys)
        assertFalse(item("al-1")!!.has("notFound"))
    }

    @Test
    fun `follows a playlist that changes, and one that is really empty`() {
        picks(pick("pl-1", 1))
        check()
        onServer["playlist:pl-1"] = listOf("b", "d")
        check()
        assertEquals(setOf("b", "d"), phone.files.keys)
        onServer["playlist:pl-1"] = emptyList()
        check()
        assertTrue(phone.files.isEmpty())
    }

    @Test
    fun `what the user deleted comes back only when it is picked again`() {
        picks(pick("pl-1", 1))
        check()
        truck.onDeletedByHand(listOf(Track(id = "a")))
        phone.files.remove("a")
        open()
        check()
        assertEquals(setOf("b"), phone.files.keys)
        assertEquals(1, item("pl-1")!!.getInt("skippedCount"))
        assertEquals(1, item("pl-1")!!.getInt("ready"))
        picks(pick("pl-1", 2))
        check()
        assertEquals(setOf("b", "a"), phone.files.keys)
        assertFalse(item("pl-1")!!.has("skippedCount"))
    }

    @Test
    fun `waits for Wi-Fi and for room, and goes on`() {
        phone.wifi = false
        assertEquals(TruckList.State.WAITING, check())
        assertTrue(phone.fetched.isEmpty())
        phone.wifi = true
        phone.room = 1_000_000_000L + SIZE
        assertEquals(TruckList.State.FULL, check())
        assertEquals("full", status.getString("state"))
        assertEquals(setOf("a"), phone.files.keys)
        assertEquals(2 * SIZE, status.getLong("needBytes"))
        phone.room = 100_000_000_000L
        assertEquals(TruckList.State.DOWNLOADING, check(deadline = time - 1))
        assertEquals(TruckList.State.IDLE, check())
    }

    @Test
    fun `tells what failed and tries it again`() {
        phone.broken += "a"
        check()
        val item = item("pl-1")!!
        assertEquals(1, item.getInt("failedCount"))
        assertEquals("a", item.getJSONArray("failed").getJSONObject(0).getString("title"))
        assertEquals(setOf("b", "c"), store.held())
        phone.broken.clear()
        check()
        assertFalse(item("pl-1")!!.has("failedCount"))
    }

    @Test
    fun `turned off, the songs go or become the user's own`() {
        check()
        TruckSettings.on = false
        runBlocking { truck.end(keepSongs = true) }
        assertEquals(3, phone.files.size)
        assertEquals(TruckList.State.OFF, check())
        assertEquals("off", status.getString("state"))
        TruckSettings.on = true
        check()
        assertEquals("They count as the user's", 0, status.getLong("totalBytes"))
        assertEquals(2, item("pl-1")!!.getInt("ready"))
        phone.files.clear()
        check()
        runBlocking { truck.end(keepSongs = false) }
        assertTrue(phone.files.isEmpty())
    }

    @Test
    fun `without picks it writes nothing`() {
        shared.texts.clear()
        assertNull(check())
        assertTrue(shared.texts.isEmpty())
    }

    private companion object {
        const val SIZE = 5_000_000L
        val SAMPLE = """
            {"type":"discus-truck","version":1,"device":"11111111-1111-1111-1111-111111111111","name":"PC","count":4}
            {"kind":"playlist","id":"pl-1","name":"Mock Mix","addedAt":1798000000000,"changedAt":1798000000000}
            {"kind":"album","id":"al-1","name":"First Light","artist":"The Mocks","addedAt":1798000100000,"changedAt":1798000100000}
            {"kind":"album","id":"al-2","name":"Second Wind","artist":"The Mocks","addedAt":1798000200000,"changedAt":1798200000000,"removed":true}
            {"kind":"playlist","id":"pl-9","name":"Road + rain","addedAt":1798000300000,"changedAt":1798000300000}
        """.trimIndent()
    }
}
