/*
 * StandbyDecksTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.app.Activity
import android.os.Looper
import java.util.concurrent.TimeUnit
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.util.CarCable
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf

@RunWith(RobolectricTestRunner::class)
class StandbyDecksTest {
    @Test
    fun `the needle goes inwards with the song`() {
        val angles = listOf(0f, 0.25f, 0.5f, 0.75f, 1f).map(VinylDeck::needleAngle)
        assertEquals(angles.sorted(), angles)
        assertTrue(angles.all { it in 0f..60f })
    }

    @Test
    fun `the tape goes from one reel to the other and none is lost`() {
        val (left, right) = CassetteDeck.packs(0f)
        val (leftLater, rightLater) = CassetteDeck.packs(1f)
        assertEquals(left, rightLater, 0.01f)
        assertEquals(right, leftLater, 0.01f)
        val (a, b) = CassetteDeck.packs(0.5f)
        assertEquals(a, b, 0.01f)
    }

    @Test
    fun `a disc turns at its own speed, or the other way`() {
        assertEquals(360f, DiscSpin.turnOf(4_000f, 4_000), 0.01f)
        assertEquals(-90f, DiscSpin.turnOf(1_000f, -4_000), 0.01f)
    }

    @Test
    fun `car mode rests when nobody touches it, and wakes`() {
        val activity = Robolectric.buildActivity(Activity::class.java).setup().get()
        val page = CarLayout(activity, null).also(activity::setContentView)
        val told = mutableListOf<Boolean>()
        page.onRest = { told.add(it) }
        page.wake()
        val main = shadowOf(Looper.getMainLooper())
        main.idleFor(CarLayout.REST_AFTER_MS - 1, TimeUnit.MILLISECONDS)
        assertFalse(page.resting)
        main.idleFor(2, TimeUnit.MILLISECONDS)
        assertTrue(page.resting)
        page.wake()
        page.rest()
        assertEquals(listOf(true, false, true), told)
    }

    @Test
    fun `a setting nobody knows is the usual one`() {
        assertEquals(StandbyLook.VINYL, StandbyLook.parse("wax"))
        assertEquals(StandbyLook.CD, StandbyLook.parse("cd"))
        assertEquals(CarCable.OFFER, CarCable.parse(null))
    }
}
