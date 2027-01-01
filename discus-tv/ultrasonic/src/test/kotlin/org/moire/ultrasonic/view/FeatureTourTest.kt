package org.moire.ultrasonic.view

import android.graphics.RectF
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class FeatureTourTest {
    @Test
    fun `opens once, Home first, and never again after Skip or the end`() {
        assertEquals(TourPart.HOME, FeatureTour.due(""))
        val afterHome = FeatureTour.after(TourPart.HOME, skipped = false)
        assertEquals(TourPart.PLAYER, FeatureTour.due(afterHome))
        assertNull(FeatureTour.due(FeatureTour.after(TourPart.PLAYER, skipped = false)))
        assertNull(FeatureTour.due(FeatureTour.after(TourPart.HOME, skipped = true)))
        assertNull(FeatureTour.due(FeatureTour.after(TourPart.PLAYER, skipped = true)))
    }

    @Test
    fun `the label stays inside the bars and off its control`() {
        val room = RectF(0f, 60f, 720f, 1500f)
        listOf(
            RectF(640f, 70f, 700f, 130f),
            RectF(0f, 1420f, 180f, 1500f),
            RectF(300f, 700f, 420f, 760f),
            RectF(0f, 60f, 100f, 1500f)
        ).forEach { at ->
            val spot = FeatureTour.place(at, 560f, 300f, room, 12f)
            val card = RectF(spot.x, spot.y, spot.x + 560f, spot.y + 300f)
            assertTrue("$card in $room", room.contains(card))
            assertTrue("$card off $at", !RectF.intersects(card, at))
        }
    }
}
