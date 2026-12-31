/*
 * DiaryTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.diary

import java.io.File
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
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class DiaryTest {
    @get:Rule
    val folder = TemporaryFolder()

    /** The sample of Disctop, in which everything is made up. */
    private val sample = """
{"type":"discus-diary","version":1,"device":"3f0d5b1e-8a21-4b7e-9c62-0a1d2e3f4a5b","name":"PC"}
{"what":"event","event":"7b1c9d2a-4e5f-4a6b-8c7d-9e0f1a2b3c4d","kind":"concert","artist":"The Example Band","title":"Sample Tour","date":"2026-05-17","venue":"Town Hall","city":"Springfield","seat":"Floor","price":"$45","with":"Sam","rating":9,"notes":"Loud.\nGood.","addedAt":1798243200000,"changedAt":1798243200000}
{"what":"songs","event":"7b1c9d2a-4e5f-4a6b-8c7d-9e0f1a2b3c4d","songs":[{"title":"Opening Song","album":"First Record","durationSec":201,"trackId":"tr-101"},{"title":"A Cover","artist":"Someone Else"},{"title":"Last One","encore":true}],"changedAt":1798243260000}
{"what":"picture","event":"7b1c9d2a-4e5f-4a6b-8c7d-9e0f1a2b3c4d","picture":"c2a1f0e9-1234-4d5c-9b8a-7f6e5d4c3b2a.jpg","role":"ticket","from":"3f0d5b1e-8a21-4b7e-9c62-0a1d2e3f4a5b","addedAt":1798243320000,"changedAt":1798243320000}
{"what":"event","event":"11111111-2222-4333-8444-555555555555","kind":"festival","title":"Summer Weekend","date":"2019-07","addedAt":1798243400000,"changedAt":1798243400000}
    """.trim()

    private class Shared : PictureFolder {
        val files = HashMap<String, ByteArray>()
        override fun all() = files.toMap()
        override fun put(name: String, bytes: ByteArray) {
            files[name] = bytes
        }
        override fun delete(name: String) {
            files.remove(name)
        }
    }

    private val shared = Shared()
    private fun diary() = Diary(folder.root, DiscDevice({ "phone" }, "Phone"), { null }, { shared })

    @Test
    fun `the lines of Disctop are read, and nothing of them is lost`() {
        val all = requireNotNull(DiaryLine.FILE.content(sample))
        assertEquals(emptyList<String>(), all.odd)
        val diary = diary()
        diary.bring(all.known)
        val (concert, festival) = diary.state.value.entries
        assertEquals("Sample Tour" to 9, concert.event.name to concert.event.rating)
        assertEquals("Loud.\nGood.", concert.event.notes)
        assertEquals("Summer Weekend", festival.event.name)
        assertEquals(listOf(null, "Someone Else", null), concert.songs.map { it.artist })
        assertEquals("tr-101", concert.songs[0].trackId)
        assertTrue(concert.pictures.single().isTicket && concert.pictures.single().file == null)
        // Changed here, its line keeps what was in it.
        val line = all.known[0].with { put("later", "kept") }
        val again = Diary(folder.newFolder(), DiscDevice({ "b" }, "B"), { null }, { null })
        again.bring(listOf(line))
        again.save(again.state.value.entries.single().event.copy(seat = null))
        val json = again.state.value.lines.single().json
        assertEquals("kept", json.getString("later"))
        assertFalse(json.has("seat"))
    }

    @Test
    fun `a picture of another name is not read`() {
        val bad = JSONObject().put("what", "picture").put("event", "e").put("picture", "../a.jpg")
        assertNull(DiaryLine.FILE.one("$bad"))
    }

    @Test
    fun `the songs are edited as lines of text`() {
        val songs = DiarySong.all(requireNotNull(DiaryLine.FILE.content(sample)).known[1].json)
        val text = DiarySong.text(songs)
        assertEquals("Opening Song\nA Cover / Someone Else\n---\nLast One", text)
        assertEquals(songs, DiarySong.read(text, songs))
        val changed = DiarySong.read("New / Them\n\nOpening Song", songs)
        assertEquals(DiarySong("New", "Them"), changed[0])
        assertEquals("tr-101", changed[1].trackId)
        assertFalse(changed[1].isEncore)
    }

    @Test
    fun `songs are found by number, or by title and artist`() {
        val songs = DiarySong.all(requireNotNull(DiaryLine.FILE.content(sample)).known[1].json)
        fun track(id: String, title: String, artist: String, album: String) =
            Track(id = id, title = title, artist = artist, album = album)
        val live = track("1", "Opening song", "The Example Band", "Live")
        val first = track("2", "Opening Song!", "The Example Band", "First record")
        val number = track("tr-101", "opening song", "Another", "")
        assertEquals(first, DiaryTracks.pick(songs[0], "The Example Band", listOf(live, first)))
        assertEquals(number, DiaryTracks.pick(songs[0], null, listOf(live, number)))
        assertNull(DiaryTracks.pick(songs[1], "The Example Band", listOf(live, first)))
    }

    @Test
    fun `pictures go to the folder, and go with their event`() {
        val diary = diary()
        val event = diary.save(DiaryEvent("", artist = "The Example Band"))
        diary.add(event.id, byteArrayOf(1, 2), isTicket = true)
        val picture = diary.state.value.entries.single().pictures.single()
        assertTrue(picture.file is File)
        assertEquals(setOf(picture.name), shared.files.keys)
        diary.caption(picture, "From row three")
        assertEquals(
            "From row three",
            diary.state.value.entries.single().pictures.single().caption
        )
        diary.remove(event.id)
        assertTrue(diary.state.value.entries.isEmpty())
        assertTrue(shared.files.isEmpty() && File(folder.root, "pictures").list()!!.isEmpty())
    }

    @Test
    fun `dates are as they are remembered`() {
        val today = LocalDate.of(2026, 12, 26)
        assertTrue(DiaryEvent("", date = "2027").isAhead(today))
        assertFalse(DiaryEvent("", date = "2026").isAhead(today))
        assertFalse(DiaryEvent("", date = "2026-12-26").isAhead(today))
        assertTrue(DiaryEvent("", date = "2026-12-27").isAhead(today))
        assertEquals("2019", DiaryEvent.shown("2019"))
        assertTrue(DiaryEvent.shown("2019-07")!!.endsWith("2019"))
        assertNull(DiaryEvent.shown("2019-7"))
        assertNull(DiaryEvent.shown("soon"))
    }

    @Test
    fun `a large picture is read smaller`() {
        assertEquals(listOf(1, 1, 2, 4), listOf(800, 4000, 4096, 9000).map(DiaryPhoto::sample))
    }
}
