package org.moire.ultrasonic.lyrics

import android.provider.DocumentsContract
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SharedLyricsTest {
    private val song =
        Track(id = "1", artist = "Artist", title = "Song", album = "Album", duration = 200)
    private val words = "[source:x]\n[00:01.000]<00:01.000>Hello <00:01.500>you<00:02.000>"

    // SHA-256 of "Artist\nSong\nAlbum\n200", as Discus Desktop names it.
    private val file = "4C41D112AC18F4293787A5C2A91A837E3A08477C9E07E50A147C3734E021088F.lrc"

    private fun with(text: String) = SharedLyrics { if (it == file) text else null }

    @Test
    fun `finds the file Discus Desktop wrote, also when the length differs by a second`() {
        assertEquals(2, with(words).find(song)?.lines?.single()?.words?.size)
        assertEquals(MOST_DETAIL, with(words).find(song.copy(duration = 201))?.detail)
        assertNull(with(words).find(song.copy(duration = 203)))
        assertNull(with(words).find(song.copy(album = "Live")))
    }

    @Test
    fun `a song without an album has an empty place for it in the name`() {
        assertEquals(lyricsKey(song.copy(album = "")), lyricsKey(song.copy(album = null)))
    }

    @Test
    fun `leaves out lyrics without word times and those that may be another version`() {
        assertNull(with("[source:none]").find(song))
        assertNull(with("[00:01.000]Hello you").find(song))
        assertNull(with("[unsure:yes]\n$words").find(song))
    }

    @Test
    fun `knows the lyrics that were timed by hand`() {
        val byHand = words.replace("[source:x]", "[source:you]")
        assertEquals(MOST_DETAIL, with(byHand).timedByHand(song)?.detail)
        assertEquals(MOST_DETAIL, with(byHand).find(song)?.detail)
        assertNull(with(words).timedByHand(song))
        assertNull(with("[00:01.000][source:you]").timedByHand(song))
    }

    @Test
    fun `looks in DiscusEdits, whichever folder was picked`() {
        fun path(picked: String) = DocumentsContract.getDocumentId(
            SharedLyrics.fileIn(DocumentsContract.buildTreeDocumentUri("a", picked), "x.lrc")
        )
        assertEquals("primary:DiscusEdits/lyrics/x.lrc", path("primary:DiscusEdits"))
        assertEquals("primary:DiscusEdits/lyrics/x.lrc", path("primary:"))
        assertEquals("primary:Music/DiscusEdits/lyrics/x.lrc", path("primary:Music"))
    }
}
