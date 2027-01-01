/*
 * CoverColourTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import java.util.Locale
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.util.CoverColour.ICON_DARK
import org.moire.ultrasonic.util.CoverColour.ICON_WHITE

class CoverColourTest {
    private fun hex(colour: Int) = "#%06X".format(colour and 0xFFFFFF)
    private fun rgb(hex: Long) = (0xFF000000 or hex).toInt()

    // UX-DESIGN.md section 2.2 samples: cover, light accent, dark accent. The same rows are the
    // acceptance test of the desktop app, so the hex must match exactly.
    private val samples = listOf(
        Triple(0xD93025L, "#D52F24", "#E46961"), // red
        Triple(0xF4F4F4L, "#6F6F6F", "#F4F4F4"), // near-white
        Triple(0x111111L, "#111111", "#8E8E8E"), // near-black
        Triple(0x12A594L, "#127C70", "#17A090"), // teal
        Triple(0x1A73E8L, "#1E6DD4", "#4F90E6"), // blue
        Triple(0x7B2FF7L, "#8042E4", "#A478EC"), // violet
        // The design table lists #856A00 / #FFCC00 for yellow, which skips its own step 1
        // (saturation cap). These are the values the written rule gives.
        Triple(0xFFD60AL, "#816F12", "#E0C229") // yellow
    )

    @Test
    fun `samples give the design table accents`() {
        samples.forEach { (cover, light, dark) ->
            hex(CoverColour.accent(rgb(cover), dark = false).accent) shouldBeEqualTo light
            hex(CoverColour.accent(rgb(cover), dark = true).accent) shouldBeEqualTo dark
        }
    }

    @Test
    fun `every accent reaches 3 to 1 against surface and track, icon 4_5 to 1`() {
        val covers = samples.map { rgb(it.first) } + listOf(
            rgb(0xFFFFFF),
            rgb(0x000000),
            rgb(0x808080),
            rgb(0xCFCAC0),
            rgb(0x46433E)
        )
        covers.forEach { cover ->
            listOf(false, true).forEach { dark ->
                val surface = if (dark) CoverColour.DARK_SURFACE else CoverColour.LIGHT_SURFACE
                val track = if (dark) CoverColour.DARK_TRACK else CoverColour.LIGHT_TRACK
                val result = CoverColour.accent(cover, dark)
                (CoverColour.contrast(result.accent, surface) >= 3.0).shouldBeTrue()
                (CoverColour.contrast(result.accent, track) >= 3.0).shouldBeTrue()
                (CoverColour.contrast(result.onAccent, result.accent) >= 4.5).shouldBeTrue()
            }
        }
    }

    @Test
    fun `near-white darkens on light and near-black lightens on dark, icons follow`() {
        val white = CoverColour.accent(rgb(0xF4F4F4), dark = false)
        white.onAccent shouldBeEqualTo ICON_WHITE
        val black = CoverColour.accent(rgb(0x111111), dark = true)
        black.onAccent shouldBeEqualTo ICON_DARK
        (CoverColour.luminance(black.accent) > CoverColour.luminance(rgb(0x111111))).shouldBeTrue()
    }

    @Test
    fun `contrast matches the WCAG reference values`() {
        // Text on page, UX-DESIGN.md section 2.1.
        fun ratio(a: Long, b: Long) =
            "%.2f".format(Locale.ROOT, CoverColour.contrast(rgb(a), rgb(b)))
        ratio(0x1B1A18, 0xF6F4F0) shouldBeEqualTo "15.83"
        ratio(0xFFFFFF, 0x000000) shouldBeEqualTo "21.00"
    }
}
