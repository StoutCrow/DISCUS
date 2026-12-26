/*
 * SharedHistoryTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.io.IOException
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.doAnswer
import org.mockito.kotlin.mock
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PlayRow
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SharedHistoryTest {
    private class Folder : HistoryFolder {
        val texts = HashMap<String, String>()
        var broken = false
        var writes = 0
        override val name = "Discus"

        override fun files() = if (broken) {
            throw IOException()
        } else {
            texts.map { HistoryFolder.Entry(it.key, it.value.length.toLong(), 0) }
        }

        override fun read(file: String) = texts.getValue(file)

        override fun write(file: String, text: String, append: Boolean) {
            writes++
            texts[file] = if (append) texts[file].orEmpty() + text else text
        }
    }

    private class Device(id: String, folder: Folder) {
        val plays = ArrayList<PlayRow>()
        private val dao = mock<OverlayDao> { on { allPlays() } doAnswer { plays.toList() } }
        val shared = SharedHistory(dao, { folder }, { id }, "Name $id", UnconfinedTestDispatcher())
        val seen get() = shared.state.value.plays.map { it.startedAt }
    }

    private val folder = Folder()
    private val phone = Device("phone", folder)
    private val desktop = Device("desktop", folder)

    @Test
    fun `each device sees the plays of the other once, however often it looks`() {
        phone.plays += play(1)
        phone.shared.onPlayed()
        desktop.plays += play(2)
        repeat(3) {
            desktop.shared.refresh()
            phone.shared.refresh()
        }

        assertEquals(listOf(1L), desktop.seen)
        assertEquals(listOf(2L), phone.seen)
        assertEquals(listOf("Name phone"), desktop.shared.state.value.devices)
        assertEquals(2, folder.writes)
    }

    @Test
    fun `a play that a restored backup put on two devices counts once`() {
        phone.plays += listOf(play(1), play(2))
        phone.shared.onPlayed()
        desktop.plays += play(1)
        desktop.shared.refresh()
        assertEquals(listOf(2L), desktop.seen)

        val third = Device("third", folder)
        third.shared.refresh()
        assertEquals(listOf(1L, 2L), third.seen.sorted())
    }

    @Test
    fun `a play that goes on replaces what was known of it`() {
        phone.plays += play(1, playedMs = 100)
        phone.shared.onPlayed()
        phone.plays[0] = play(1, playedMs = 200)
        phone.shared.onPlayed()
        desktop.shared.refresh()

        assertEquals(listOf(200L), desktop.shared.state.value.plays.map { it.playedMs })
    }

    @Test
    fun `clearing the history clears it for the others`() {
        phone.plays += play(1)
        phone.shared.onPlayed()
        desktop.shared.refresh()
        phone.plays.clear()
        phone.shared.onPlayed()
        desktop.shared.refresh()

        assertTrue(desktop.seen.isEmpty())
    }

    @Test
    fun `plays that could not be written follow later`() {
        folder.broken = true
        phone.plays += play(1)
        phone.shared.onPlayed()
        assertTrue(phone.shared.state.value.failed)

        folder.broken = false
        phone.plays += play(2)
        phone.shared.onPlayed()
        desktop.shared.refresh()
        assertEquals(listOf(1L, 2L), desktop.seen)
    }

    @Test
    fun `a file that is only half there keeps the plays it had`() {
        phone.plays += play(1)
        phone.shared.onPlayed()
        desktop.shared.refresh()
        folder.texts[HistoryFile.nameOf("phone")] = "{\"type\":\"disc"
        desktop.shared.refresh()
        assertEquals(listOf(1L), desktop.seen)
    }

    @Test
    fun `lines that make no sense and newer versions are left alone`() {
        val header = HistoryFile.header("pc", "PC")
        val good = "{\"startedAt\":5,\"title\":\"Song\",\"artist\":\"Band\",\"new\":true}\n"
        val file = HistoryFile.parse(header + "nonsense\n{\"startedAt\":6}\n" + good + "{\"star")
        assertEquals(listOf(5L), file?.plays?.map { it.startedAt })
        assertNull(HistoryFile.parse(header.replace("\"version\":1", "\"version\":2") + good))
    }

    @Test
    fun `a line from the PC is read, with escaped letters and without what it doesn't know`() {
        val line =
            "{\"startedAt\":5,\"playedMs\":9,\"title\":\"D\\u00e9j\\u00e0 vu \\ud83c\\udfb5\"," +
                "\"artist\":\"Bj\\u00f6rk\"}\n"
        val play = HistoryFile.parse(HistoryFile.header("pc", "PC") + line)!!.plays.single()
        assertEquals("D\u00e9j\u00e0 vu \uD83C\uDFB5", play.title)
        assertEquals("Bj\u00f6rk", play.artist)
        assertNull(play.album)
        // Never an id a server could know.
        assertEquals("pc@5", play.trackId)
    }

    @Test
    fun `a conflict copy is not read`() {
        assertTrue(HistoryFile.isHistory("history-a.jsonl"))
        assertEquals(false, HistoryFile.isHistory("history-a.sync-conflict-20261223.jsonl"))
    }

    private fun play(at: Long, playedMs: Long = 100) = PlayRow(
        startedAt = at,
        trackKey = "",
        trackId = "id$at",
        serverId = 1,
        title = "Song $at",
        artist = "Band",
        artistId = null,
        album = "Album",
        albumId = null,
        parent = null,
        coverArt = null,
        path = null,
        suffix = null,
        durationSec = 200,
        playedMs = playedMs
    )
}
