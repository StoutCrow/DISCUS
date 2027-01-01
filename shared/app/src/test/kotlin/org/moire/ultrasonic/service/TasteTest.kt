/*
 * TasteTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.io.IOException
import kotlin.random.Random
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.anyOrNull
import org.mockito.kotlin.doAnswer
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.verify
import org.moire.ultrasonic.data.overlay.TrackLinkRow
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.sync.OpKind
import org.moire.ultrasonic.sync.OverlayFixture
import org.robolectric.RobolectricTestRunner

/** Likes and dislikes, saved as Discus Desktop saves them (its docs/likes.md). */
@RunWith(RobolectricTestRunner::class)
class TasteTest {
    private val f = OverlayFixture()

    /** The lists of the server: id to name and songs. */
    private val lists = sortedMapOf<String, Pair<String, MutableList<String>>>()
    private var broken: String? = null
    private var online = true
    private var readOnly = false
    private val scope = CoroutineScope(Dispatchers.Unconfined)

    private val service: MusicService = mock {
        on { getTasteLists() } doAnswer {
            if (!online) throw IOException("away")
            lists.map { (id, list) -> Playlist(id, list.first) }
        }
        on { getTasteSongs(any()) } doAnswer {
            val id = it.getArgument<String>(0)
            if (id == broken) throw IOException("broken")
            lists.getValue(id).second.map(::song)
        }
        on { createPlaylist(anyOrNull(), anyOrNull(), any()) } doAnswer {
            val songs = it.getArgument<List<Track>>(2).map(Track::id)
            lists["new"] = it.getArgument<String>(1) to songs.toMutableList()
        }
        on { addSongToPlaylist(any(), any()) } doAnswer {
            lists.getValue(it.getArgument(0)).second += it.getArgument<String>(1)
        }
        on { removeSongFromPlaylist(any(), any()) } doAnswer {
            lists.getValue(it.getArgument(0)).second.removeAt(it.getArgument<Int>(1))
            Unit
        }
    }
    private val taste = Taste(
        f.dao,
        f.outbox,
        Taste.Server({ 1 }, { !readOnly }, { service }),
        scope,
        f.clock
    )

    @After
    fun tearDown() {
        scope.cancel()
        f.close()
    }

    private fun song(id: String) = Track(id, serverId = 1, title = "Title $id", artist = "Band")

    private fun file(id: String) = Track(
        "local-sd:external:7",
        title = "Title $id",
        artist = "Band",
        path = "/music/$id.mp3"
    )

    private fun book() = TasteBook(f.dao.allTaste())

    private fun list(id: String, mark: Mark, vararg songs: String) {
        lists[id] = mark.listName to songs.toMutableList()
    }

    private fun sendAll() = f.dao.allOps().forEach {
        Taste.send(service, it.remoteId.orEmpty(), Mark.named(it.payload))
        f.dao.deleteOp(it.id)
    }

    @Test
    fun `the first like makes a list, the next one goes into it`() {
        taste.toggle(song("a"), Mark.LIKE)
        taste.toggle(song("b"), Mark.LIKE)
        assertEquals(Mark.LIKE, book().of(song("a")))
        assertEquals(emptyMap<String, Any>(), lists.toMap())
        sendAll()
        assertEquals("Discus likes" to listOf("a", "b"), lists["new"])
    }

    @Test
    fun `pressing the active mark takes it off, the other one replaces it`() {
        list("1", Mark.LIKE, "a", "b", "a")
        list("2", Mark.DISLIKE, "c")
        taste.refresh()
        taste.toggle(song("a"), Mark.DISLIKE)
        assertEquals(1, f.dao.allOps().size)
        sendAll()
        assertEquals(listOf("b"), lists["1"]?.second)
        assertEquals(listOf("c", "a"), lists["2"]?.second)
        taste.toggle(song("a"), Mark.DISLIKE)
        sendAll()
        assertNull(book().of(song("a")))
        assertEquals(listOf("c"), lists["2"]?.second)
    }

    @Test
    fun `lists of the same name are read as one, and the first gets the songs`() {
        list("9", Mark.LIKE, "a")
        list("3", Mark.LIKE, "b")
        taste.refresh()
        assertEquals(setOf(Mark.LIKE), listOf("a", "b").map { book().of(song(it)) }.toSet())
        Taste.send(service, "c", Mark.LIKE)
        assertEquals(listOf("b", "c"), lists["3"]?.second)
        Taste.send(service, "a", null)
        assertEquals(emptyList<String>(), lists["9"]?.second)
        verify(service, never()).createPlaylist(any(), anyOrNull(), any())
    }

    @Test
    fun `a song in both lists is disliked`() {
        list("1", Mark.LIKE, "a")
        list("2", Mark.DISLIKE, "a")
        taste.refresh()
        assertEquals(Mark.DISLIKE, book().of(song("a")))
    }

    @Test
    fun `what cannot be read stays, what is gone goes`() {
        list("1", Mark.LIKE, "a")
        list("2", Mark.DISLIKE, "b")
        taste.refresh()
        broken = "1"
        lists["2"]?.second?.clear()
        taste.refresh()
        assertEquals(Mark.LIKE, book().of(song("a")))
        assertNull(book().of(song("b")))
        online = false
        taste.refresh()
        assertEquals(Mark.LIKE, book().of(song("a")))
    }

    @Test
    fun `a mark the server has not heard of survives reading its lists`() {
        list("1", Mark.LIKE, "a")
        taste.refresh()
        taste.set(song("a"), null)
        taste.set(song("b"), Mark.DISLIKE)
        taste.refresh()
        assertNull(book().of(song("a")))
        assertEquals(Mark.DISLIKE, book().of(song("b")))
    }

    @Test
    fun `a heart counts for more, and leaves nothing behind`() {
        taste.set(song("a"), Mark.DISLIKE)
        val hearted = song("a").apply { starred = true }
        assertNull(book().of(hearted))
        assertEquals(TasteBook.HEART, book().weight(hearted))
        taste.toggle(hearted, Mark.LIKE)
        assertEquals(Mark.DISLIKE, book().of(song("a")))
        taste.set(hearted, null)
        assertNull(book().of(song("a")))
        assertEquals("", f.dao.allOps().single().payload)
    }

    @Test
    fun `a song that is only on the phone keeps its mark there`() {
        taste.toggle(file("a"), Mark.LIKE)
        assertEquals(Mark.LIKE, book().of(file("a")))
        assertEquals(0, f.dao.allOps().size)
        list("1", Mark.LIKE)
        taste.refresh()
        assertEquals(Mark.LIKE, book().of(file("a")))
        taste.toggle(file("a"), Mark.LIKE)
        assertNull(book().of(file("a")))
    }

    @Test
    fun `a file whose song is on the server is marked there`() {
        f.dao.upsertLink(TrackLinkRow(TrackLinkRow.SD, "external", "/music/a.mp3", "key"))
        f.dao.upsertLink(TrackLinkRow(TrackLinkRow.SERVER, "1", "a", "key"))
        taste.toggle(file("a"), Mark.DISLIKE)
        val op = f.dao.allOps().single()
        assertEquals(OpKind.TASTE.name to "a", op.kind to op.remoteId)
        assertEquals(Mark.DISLIKE, book().of(file("a")))
        assertEquals(Mark.DISLIKE, book().of(song("a")))
    }

    @Test
    fun `a server that is only read hears nothing`() {
        readOnly = true
        taste.toggle(song("a"), Mark.LIKE)
        list("1", Mark.LIKE)
        taste.refresh()
        assertEquals(Mark.LIKE, book().of(song("a")))
        assertEquals(0, f.dao.allOps().size)
    }

    @Test
    fun `two songs of a server with the same name have marks of their own`() {
        val live = song("a").copy(id = "live")
        taste.set(song("a"), Mark.LIKE)
        assertNull(book().of(live))
        taste.toggle(live, Mark.DISLIKE)
        assertEquals(Mark.LIKE, book().of(song("a")))
    }

    @Test
    fun `shuffling brings hearts early and dislikes last, and leaves none out`() {
        taste.set(song("bad"), Mark.DISLIKE)
        val songs = (1..9).map { song("$it") } + song("bad") +
            song("best").apply { starred = true }
        val places = (1..200).map { seed ->
            val order = book().shuffled(songs, Random(seed)).map { it.id }
            assertEquals("bad", order.last())
            assertEquals(songs.size, order.size)
            order.indexOf("best")
        }
        assertEquals(true, places.average() < 3.5)
        assertEquals(false, book().wanted(songs).any { it.id == "bad" })
    }

    @Test
    fun `a mix picks no disliked song and prefers hearts to likes`() {
        fun rock(id: String) = song(id).copy(artist = "Artist $id", genre = "Rock")
        val wish = MixWish(
            listOf(rock("seed")),
            count = 2,
            liked = setOf(SongMix.keyOf(rock("liked")))
        )
        val songs = (1..9).map { rock("$it") } + rock("liked") +
            rock("best").apply { starred = true }
        repeat(20) {
            val picks = SongMix(wish, songs, Random(it)).pick().map(Track::id)
            assertEquals(true, "best" in picks)
        }
    }

    @Test
    fun `the queue shuffles as before when nothing is marked`() {
        val order = intArrayOf(0, 3, 1, 2)
        val random = java.util.Random(1)
        assertEquals(order, ShuffleOrderCoordinator.weighted(order, 1, random) { 1 })
        val moved = ShuffleOrderCoordinator.weighted(order, 1, random) { if (it == 3) 0 else 1 }
        assertEquals(0 to 3, moved.first() to moved.last())
        assertEquals(order.toSet(), moved.toSet())
    }

    @Test
    fun `only the user's own lists are lists of marks`() {
        val mine = Playlist("1", "Discus likes", owner = "Me")
        assertEquals(true, Mark.isList(mine, "me"))
        assertEquals(true, Mark.isList(mine.copy(owner = ""), "me"))
        assertEquals(false, Mark.isList(mine.copy(owner = "you"), "me"))
        assertEquals(false, Mark.isList(mine.copy(name = "discus likes"), "me"))
    }
}
