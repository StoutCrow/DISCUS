package org.moire.ultrasonic.util

import androidx.core.graphics.ColorUtils
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class CoverWashTest {
    private class Theme(val page: Long, val text: Long)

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
        val themes = listOf(
            Theme(0xFFF6F4F0, 0xFF1B1A18),
            Theme(0xFF141311, 0xFFEDEBE6),
            Theme(0xFF000000, 0xFFEDEBE6)
        )
        for (theme in themes) {
            for (cover in covers) {
                val page = CoverColor.wash(theme.page.toInt(), theme.text.toInt(), cover.toInt())
                // As in color/player_muted.xml.
                val small = ColorUtils.blendARGB(page, theme.text.toInt(), 0.8f)
                val muted = ColorUtils.calculateContrast(small, page)
                val name = "%x on %x: %.2f".format(cover, theme.page, muted)
                assertTrue(name, ColorUtils.calculateContrast(theme.text.toInt(), page) >= 8.0)
                assertTrue(name, muted >= 4.5)
            }
        }
    }
}
