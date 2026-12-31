package org.moire.ultrasonic.util

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class CoverColorTest {
    private fun red(c: Int) = c shr 16 and 0xFF
    private fun green(c: Int) = c shr 8 and 0xFF
    private fun blue(c: Int) = c and 0xFF

    @Test
    fun `grey cover gives its grey`() {
        val grey = 0xFF808080.toInt()
        assertEquals(grey, CoverColor.dominant(IntArray(16) { grey }))
    }

    @Test
    fun `colourful pixels outweigh dark and grey ones`() {
        // A quarter red, the rest black and grey: the plain average would be dark grey-brown.
        val pixels = IntArray(16) { i ->
            when {
                i < 4 -> 0xFFE02020.toInt()
                i < 10 -> 0xFF101010.toInt()
                else -> 0xFF909090.toInt()
            }
        }
        val c = CoverColor.dominant(pixels)
        assertTrue("red should lead: ${Integer.toHexString(c)}", red(c) > green(c) + 100)
        assertTrue(red(c) > blue(c) + 100)
    }

    @Test
    fun `red and yellow give the bigger colour, not a blend`() {
        val red = 0xFFD02010.toInt()
        val yellow = 0xFFF0E020.toInt()
        val pixels = IntArray(20) { i -> if (i < 12) red else yellow }
        assertEquals(red, CoverColor.dominant(pixels))
    }

    @Test
    fun `visualizerPalette builds three harmonious colours from cover palette`() {
        val red = 0xFFD02010.toInt()
        val blue = 0xFF1840D8.toInt()
        val palette = CoverColor.visualizerPalette(intArrayOf(red, blue, red), fallback = red)
        assertEquals(3, palette.size)
        assertTrue("Primary and secondary should differ", palette[0] != palette[1])
        assertTrue("Highlight should differ from primary", palette[2] != palette[0])
    }

    @Test
    fun `visualizerPalette creates analogous harmony when cover is monochrome or null`() {
        val fallback = 0xFF4488CC.toInt()
        val palette = CoverColor.visualizerPalette(null, fallback)
        assertEquals(3, palette.size)
        assertTrue("Analogous secondary should differ from primary", palette[0] != palette[1])
        assertTrue("Highlight should be lighter than primary", palette[2] != palette[0])
    }
}
