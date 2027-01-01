/*
 * YearInMusicTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneOffset
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.moire.ultrasonic.data.overlay.PlayRow

class YearInMusicTest {
    private fun play(
        at: String,
        title: String,
        artist: String? = "Band",
        album: String? = "Album",
        id: String = "id $title",
        length: Int = 200
    ) = PlayRow(
        LocalDateTime.parse(at).toInstant(ZoneOffset.UTC).toEpochMilli(),
        title, id, 1, title, artist, null, album, null, null, null, null, null, length, 60_000
    )

    private fun of(plays: List<PlayRow>, year: Int, today: String = "2026-12-26") =
        YearInMusic.of(plays, year, LocalDate.parse(today), ZoneOffset.UTC)

    @Test
    fun `one song on two servers is one song`() {
        val year = checkNotNull(
            of(
                listOf(
                    play("2026-01-02T10:00", "Song"),
                    play("2026-01-02T11:00", "song ", id = "other", length = 203),
                    play("2026-02-01T10:00", "Song", id = "longer", length = 300),
                    play("2026-02-01T10:00", "Song", id = "longer", length = 300)
                ),
                2026
            )
        )
        assertEquals(3, year.plays)
        assertEquals(2, year.songs)
        assertEquals(
            listOf("song " to 2, "Song" to 1),
            year.topSongs.map {
                it.play.title to
                    it.plays
            }
        )
        assertEquals(180_000, year.playedMs)
        assertEquals(2, year.days)
        assertFalse(year.startedLate)
        assertEquals(12, year.parts.size)
        assertEquals(listOf(120_000L, 60_000L, 0L), year.parts.take(3).map { it.playedMs })
    }

    @Test
    fun `an album with many artists is one, but not a greatest hits`() {
        val year = checkNotNull(
            of(
                listOf(
                    play("2026-01-01T10:00", "A", "One", "Mix"),
                    play("2026-01-01T11:00", "B", "Two", "Mix"),
                    play("2026-01-01T12:00", "C", "One", "Greatest Hits"),
                    play("2026-01-01T13:00", "D", "Two", "Greatest Hits")
                ),
                2026
            )
        )
        assertEquals(
            listOf("Mix" to null, "Greatest Hits" to "One", "Greatest Hits" to "Two"),
            year.topAlbums.map { it.play.album to it.artist }
        )
        assertEquals(listOf("One", "Two"), year.topArtists.map { it.play.artist })
    }

    @Test
    fun `a history that began late is told day by day`() {
        val plays = listOf(play("2026-12-10T10:00", "A"), play("2026-12-12T10:00", "B"))
        val year = checkNotNull(of(plays, 2026))
        assertTrue(year.startedLate && year.byDay)
        assertEquals(LocalDate.parse("2026-12-10"), year.from)
        assertEquals(LocalDate.parse("2026-12-26"), year.to)
        assertEquals(17, year.parts.size)
        assertNull(of(plays, 2025))
        assertEquals(setOf(2026), YearInMusic.years(plays, ZoneOffset.UTC))
    }
}
