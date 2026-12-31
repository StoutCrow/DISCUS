/*
 * ShelfMoodAndCdrTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.moire.ultrasonic.adapters.DiscItem
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscDetail
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.TitleDetail

class ShelfMoodAndCdrTest {
    @Test
    fun `shelf mood cycles warm studio darkroom`() {
        assertEquals(ShelfMood.STUDIO, ShelfMood.WARM.next())
        assertEquals(ShelfMood.DARKROOM, ShelfMood.STUDIO.next())
        assertEquals(ShelfMood.WARM, ShelfMood.DARKROOM.next())
        assertEquals(ShelfMood.WARM, ShelfMood.parse(null))
        assertEquals(ShelfMood.DARKROOM, ShelfMood.parse("darkroom"))
    }

    @Test
    fun `burned cdr detects mixtape cds only`() {
        val mixCd = DiscItem(
            disc = Disc(DiscFormat.CD, "Mixtape", "Late Night Drive"),
            album = null
        )
        val noteCdr = DiscItem(
            disc = Disc(DiscFormat.CD, "Various", "Summer 2004"),
            album = null,
            detail = DiscDetail(
                format = "cd",
                artist = "Various",
                album = "Summer 2004",
                details = mapOf(TitleDetail.NOTE to "Burned CD-R for the car")
            )
        )
        val regularCd = DiscItem(
            disc = Disc(DiscFormat.CD, "Radiohead", "OK Computer", 1997),
            album = null
        )
        val mixTape = DiscItem(
            disc = Disc(DiscFormat.TAPE, "Mixtape", "Late Night Drive"),
            album = null
        )

        assertTrue(mixCd.isBurnedCdr)
        assertTrue(noteCdr.isBurnedCdr)
        assertFalse(regularCd.isBurnedCdr)
        assertFalse(mixTape.isBurnedCdr)
    }
}
