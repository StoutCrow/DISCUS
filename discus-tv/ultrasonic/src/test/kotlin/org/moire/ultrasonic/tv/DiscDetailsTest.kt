/*
 * DiscDetailsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.view.analog.AnalogLook

class DiscDetailsTest {
    @Test
    fun `extracts all extended human credit roles when present`() {
        val album = Album(
            id = "alb-001",
            title = "Night Drive [Producer: Nigel Godrich; Mastering: Bob Ludwig; Mixing: Alan Moulder]",
            artist = "The Runners",
            year = 2024,
            genre = "Electronic",
            coverArt = "cov-1",
            path = "/Music/Artwork: Storm Studios; Photographer: Anton Corbijn; Studio: Abbey Road; Pressing: Optimal Media; Matrix/Runout: OM-9942-A"
        )
        val tracks = (1..10).map { i ->
            Track(
                id = "trk-$i",
                title = "Track $i",
                duration = 210,
                suffix = "flac",
                bitRate = 960
            )
        }

        val detail = DiscDetails.build(
            album,
            tracks,
            artistIntent = false,
            analogLook = AnalogLook.VINYL
        )
        val byRole = detail.credits.associateBy { it.role }

        assertEquals("Nigel Godrich", byRole[CreditRole.PRODUCER]?.name)
        assertEquals("Bob Ludwig", byRole[CreditRole.MASTERING]?.name)
        assertEquals("Alan Moulder", byRole[CreditRole.MIXING]?.name)
        assertEquals("Storm Studios", byRole[CreditRole.ARTWORK]?.name)
        assertEquals("Anton Corbijn", byRole[CreditRole.PHOTOGRAPHER]?.name)
        assertEquals("Abbey Road", byRole[CreditRole.STUDIO]?.name)
        assertEquals("Optimal Media", byRole[CreditRole.PRESSING]?.name)
        assertEquals("OM-9942-A", byRole[CreditRole.MATRIX_RUNOUT]?.name)
    }

    @Test
    fun `builds multi-page booklet with sequential page numbers`() {
        val album = Album(
            id = "alb-booklet",
            title = "Double Feature",
            artist = "Sample Artist",
            year = 1999,
            genre = "Jazz"
        )
        val tracks = (1..12).map { i ->
            Track(id = "t-$i", title = "Movement $i", duration = 180, suffix = "flac")
        }

        val detail = DiscDetails.build(album, tracks)
        assertTrue(detail.bookletPages.size >= 4)
        detail.bookletPages.forEachIndexed { idx, page ->
            assertEquals(idx + 1, page.pageNumber)
            assertEquals(detail.bookletPages.size, page.totalPages)
            assertTrue(page.body.isNotBlank())
        }
    }

    @Test
    fun `finds all matching albums for a clicked credit chip`() {
        val matching1 = Album(
            id = "a1",
            title = "First [Producer: Rick Rubin]",
            artist = "Artist One"
        )
        val matching2 = Album(
            id = "a2",
            title = "Second [Produced by: Rick Rubin]",
            artist = "Artist Two"
        )
        val unrelated = Album(
            id = "a3",
            title = "Third [Producer: Brian Eno]",
            artist = "Artist Three"
        )

        val matches = DiscDetails.findMatchingAlbums(
            listOf(matching1, matching2, unrelated),
            CreditEntry(CreditRole.PRODUCER, "rick rubin")
        )

        assertEquals(listOf("a1", "a2"), matches.map { it.id })
    }
}
