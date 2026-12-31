/*
 * AnalogEraTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import org.junit.Assert.assertEquals
import org.junit.Test

class AnalogEraTest {
    @Test
    fun `pre-1982 releases select vinyl`() {
        assertEquals(AnalogLook.VINYL, AnalogLook.forEra(1969))
        assertEquals(AnalogLook.VINYL, AnalogLook.forEra(1981))
    }

    @Test
    fun `1982 to 1992 releases select cassette`() {
        assertEquals(AnalogLook.CASSETTE, AnalogLook.forEra(1982))
        assertEquals(AnalogLook.CASSETTE, AnalogLook.forEra(1987))
        assertEquals(AnalogLook.CASSETTE, AnalogLook.forEra(1992))
    }

    @Test
    fun `1993 and newer releases select cd`() {
        assertEquals(AnalogLook.CD, AnalogLook.forEra(1993))
        assertEquals(AnalogLook.CD, AnalogLook.forEra(2024))
    }

    @Test
    fun `unknown year uses fallback`() {
        assertEquals(AnalogLook.VINYL, AnalogLook.forEra(null, fallback = AnalogLook.VINYL))
        assertEquals(AnalogLook.CD, AnalogLook.forEra(0, fallback = AnalogLook.CD))
    }

    @Test
    fun `mixtapes select cassette or burned cd-r`() {
        assertEquals(
            AnalogLook.CASSETTE,
            AnalogLook.forEra(1975, isMixtape = true, fallback = AnalogLook.VINYL)
        )
        assertEquals(
            AnalogLook.CD,
            AnalogLook.forEra(1985, isMixtape = true, fallback = AnalogLook.CD)
        )
    }
}
