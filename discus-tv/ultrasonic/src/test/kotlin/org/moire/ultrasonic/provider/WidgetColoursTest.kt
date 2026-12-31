package org.moire.ultrasonic.provider

import android.graphics.Color
import androidx.core.graphics.ColorUtils
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider.Companion.tinted
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class WidgetColoursTest {
    @Test
    fun `text stays readable on every cover colour in both themes`() {
        val covers = listOf(Color.WHITE, Color.BLACK, Color.YELLOW, Color.RED, Color.BLUE)
        val themes = listOf(0xFF1D1B20 to 0xFFE6E0E9, 0xFFF3EDF7 to 0xFF1D1B20)
        for ((background, text) in themes) {
            for (cover in covers) {
                val shown = tinted(background.toInt(), cover, text.toInt())
                (ColorUtils.calculateContrast(text.toInt(), shown) >= 7).shouldBeTrue()
            }
        }
    }
}
