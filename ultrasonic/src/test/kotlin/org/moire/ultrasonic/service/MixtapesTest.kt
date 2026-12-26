/*
 * MixtapesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.io.File
import java.io.IOException
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.mock
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class MixtapesTest {
    @get:Rule
    val temporary = TemporaryFolder()

    @Before
    fun setUp() {
        bootstrapTestUApp()
    }

    @After
    fun tearDown() {
        UApp.instance = null
    }

    /** The mixtape is word for word the one in docs/made-sample.json of Disctop. */
    private val tape = """{"id":"tape1","name":"Summer drive","note":"Windows down",""" +
        """"minutes":60,"color":"#12868C","cover":"tape-tape1-0a1b2c3d.jpg",""" +
        """"changedAt":1766620800000,"sideA":[{"title":"One","artist":"Artist",""" +
        """"album":"Album","durationSec":200}],"sideB":[{"title":"Two","artist":"Artist",""" +
        """"album":"Album","durationSec":200,"trackId":"id-Two"}]}"""
    private val list = """{"id":"list1","name":"Evening","changedAt":5,"songs":[""" +
        """{"title":"Two","artist":"Artist","album":"Album","durationSec":200}]}"""

    private fun file(tapes: String = tape, lists: String = list) =
        """{"type":"discus-made","version":1,"device":"pc-1","name":"PC","mixtapes":[$tapes],""" +
            """"playlists":[$lists]}"""

    private class Folder(val texts: Map<String, String>) : HistoryFolder {
        var reads = 0
        override val name = "sync"
        override fun files() =
            texts.map { HistoryFolder.Entry(it.key, it.value.length.toLong(), 0) }

        override fun read(file: String): String {
            reads++
            return texts[file] ?: throw IOException("not here")
        }

        override fun write(file: String, text: String, append: Boolean) =
            throw IOException("This side only reads")
    }

    private fun song(title: String, seconds: Int = 200) =
        Track(id = title, title = title, artist = "artist", album = "ALBUM", duration = seconds)

    private fun made(
        songs: List<Track>,
        files: List<String> = listOf(file()),
        pictures: HistoryFolder? = null
    ): MadeLists {
        val service = mock<MusicService> {
            on { getSongs(any(), any()) } doReturn MusicDirectory()
        }
        val factory = mock<MusicServiceFactory> { on { getMusicService() } doReturn service }
        val library = mock<UnifiedLibraryRepository> {
            on { withSdSongs(any(), any()) } doReturn songs
        }
        val folder = Folder(files.withIndex().associate { "made-pc-${it.index}.json" to it.value })
        val disctop = FromDisctop { folder }.apply { read() }
        val cache = File(temporary.root, "tapes")
        return MadeLists(AllSongs(factory, library), disctop, { pictures }, cache)
    }

    @Test
    fun `mixtapes come first and both kinds find their songs`() {
        val lists = made(listOf(song("Two"), song("One")))
        assertEquals(listOf("Summer drive", "Evening"), lists.list().map { it.name })
        assertTrue(lists.list().all { isMadeListId(it.id) })
        val found = lists.find(lists.list().first().id)!!
        assertEquals(listOf("One"), found.sideA.map { it.id })
        assertEquals(listOf("Two"), found.sideB.map { it.id })
        assertEquals(MadeList.Tape("Windows down", 60, 0x12868C, COVER), found.list.tape)
        assertEquals(listOf("Two"), lists.find(lists.list().last().id)!!.songs.map { it.id })
        assertNull(lists.find("disctop-tape:other"))
    }

    @Test
    fun `songs that are not here are counted`() {
        val lists = made(listOf(song("Two"), song("One", seconds = 400)))
        val found = lists.find("disctop-tape:tape1")!!
        assertEquals(1, found.missing)
        assertTrue(found.sideA.isEmpty())
    }

    @Test
    fun `the newest of two PCs wins, and broken ones are left out`() {
        val newer = tape.replace("1766620800000", "1766620800001").replace("Summer", "Winter")
        val nameless = tape.replace("Summer drive", "").replace("tape1", "tape2")
        val other = file("$newer,$nameless", "").replace("pc-1", "pc-2")
        val lists = made(emptyList(), listOf(file(), other))
        assertEquals(listOf("Winter drive", "Evening"), lists.list().map { it.name })
    }

    @Test
    fun `a colour or cover that is none is left out`() {
        listOf("../x.jpg", "a/b.jpg", "x.png").forEach {
            val odd = tape.replace(COVER, it).replace("#12868C", "teal")
            val read = MadeFile.parse(file(odd))!!.made.first().tape!!
            assertNull(it, read.cover)
            assertNull(read.colour)
        }
    }

    @Test
    fun `a cover is fetched once, and one that is not there yet is asked for again`() {
        val away = Folder(emptyMap())
        val id = "disctop-tape:tape1"
        val waiting = made(emptyList(), pictures = away)
        assertEquals("a plain card", 100, waiting.picture(id, 100)!!.width)
        waiting.picture(id, 100)
        assertEquals(2, away.reads)
        val here = Folder(mapOf(COVER to "picture"))
        val lists = made(emptyList(), pictures = here)
        assertNotNull(lists.picture(id, 100))
        lists.picture(id, 100)
        assertEquals(1, here.reads)
        assertNull(lists.picture("disctop-list:list1", 100))
    }

    @Test
    fun `the tape is known while the queue starts with it`() {
        val found = made(listOf(song("One"), song("Two"))).find("disctop-tape:tape1")!!
        TapeDeck.put(found)
        val tape = TapeDeck.inside(listOf("One", "Two", "More"))!!
        assertEquals("Summer drive", tape.name)
        assertFalse(tape.isSideB(0))
        assertTrue(tape.isSideB(1))
        assertNull(TapeDeck.inside(listOf("Two", "One")))
        assertNull(TapeDeck.inside(listOf("One")))
        assertTrue(TapeDeck.endsWith(listOf("One", "Two")))
        assertFalse(TapeDeck.endsWith(listOf("One", "Two", "More")))
        assertFalse("an empty queue is no tape", TapeDeck.endsWith(emptyList()))
    }

    @Test
    fun `the reels follow the side, which a long one fills`() {
        val tape = PlayingTape("t", 10, null, listOf("a", "b", "c"), listOf(100, 200, 600), 2)
        assertEquals(0.0, tape.part(0, 0), 0.001)
        assertEquals(0.5, tape.part(1, 50_000), 0.001)
        assertEquals("side B starts over", 0.0, tape.part(2, 0), 0.001)
        assertEquals("longer than the tape", 1.0, tape.part(2, 600_000), 0.001)
    }

    private companion object {
        const val COVER = "tape-tape1-0a1b2c3d.jpg"
    }
}
