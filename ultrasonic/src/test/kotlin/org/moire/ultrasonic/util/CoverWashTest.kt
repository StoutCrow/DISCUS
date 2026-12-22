package org.moire.ultrasonic.util

import androidx.core.graphics.ColorUtils
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class CoverWashTest {
    private val text = 0xFFEDEBE6.toInt()

    @Test
    fun `text stays readable on any washed cover`() {
        val covers = listOf(
            0xFF000000,
            0xFFFFFFFF,
            0xFFE02020,
            0xFF1040D0,
            0xFFF0E020,
            0xFF20C040,
            0xFF808080
        )
        for (cover in covers) {
            val page = CoverColor.wash(text, cover.toInt())
            // As in color/player_muted.xml.
            val small = ColorUtils.blendARGB(page, text, 0.8f)
            val muted = ColorUtils.calculateContrast(small, page)
            val name = "%x: %.2f".format(cover, muted)
            assertTrue(name, ColorUtils.calculateContrast(text, page) >= 8.0)
            assertTrue(name, muted >= 4.5)
        }
    }

    @Test
    fun `a cover in two hues gives both, the darker one on top`() {
        val navy = 0xFF102070.toInt()
        val pink = 0xFFE0209A.toInt()
        val (_, top, bottom) = CoverColor.palette(IntArray(100) { if (it < 20) pink else navy })
        assertEquals(navy, top)
        assertEquals(pink, bottom)
    }

    @Test
    fun `a cover in one colour still fades`() {
        val (main, top, bottom) = CoverColor.palette(IntArray(100) { 0xFFE02020.toInt() })
        assertEquals(main, bottom)
        assertTrue(ColorUtils.calculateLuminance(top) < ColorUtils.calculateLuminance(bottom))
    }

    @Test
    fun `a dark cover does not take its second colour from a small patch`() {
        val red = 0xFFE02020.toInt()
        val black = 0xFF101010.toInt()
        val green = 0xFF209040.toInt()
        val pixels = IntArray(100) {
            if (it < 20) {
                red
            } else if (it < 24) {
                green
            } else {
                black
            }
        }
        val (_, top, bottom) = CoverColor.palette(pixels)
        assertEquals(black, top)
        assertEquals(red, bottom)
    }
}
