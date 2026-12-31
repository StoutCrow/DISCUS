/*
 * DiscSpinSongTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.app.Activity
import android.view.View
import java.time.Duration
import java.util.concurrent.TimeUnit
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.shadows.ShadowChoreographer
import org.robolectric.shadows.ShadowLooper

/** The record on a real screen: 20 seconds of a song are one turn. */
@RunWith(RobolectricTestRunner::class)
class DiscSpinSongTest {
    private lateinit var record: View
    private lateinit var spin: DiscSpin

    @Before
    fun setUp() {
        // Frames come as time passes; else the first one would never let go.
        ShadowChoreographer.setPaused(true)
        ShadowChoreographer.setFrameDelay(Duration.ofMillis(16))
        val activity = Robolectric.buildActivity(Activity::class.java).setup().get()
        record = View(activity)
        activity.setContentView(record)
        spin = DiscSpin { record }
        spin.visible = true
        spin.allowed = true
    }

    private fun pass(seconds: Long) = ShadowLooper.idleMainLooper(seconds, TimeUnit.SECONDS)

    private fun assertAngle(degrees: Float) =
        assertEquals(0f, DiscSpin.shortest(degrees - record.rotation), 3f)

    @Test
    fun `it turns while the song plays and stops with it`() {
        spin.at(0)
        spin.playing = true
        pass(5)
        assertAngle(90f)

        spin.playing = false
        pass(5)
        assertAngle(90f)

        spin.playing = true
        pass(5)
        assertAngle(180f)
    }

    @Test
    fun `it follows a seek, playing or paused`() {
        spin.at(10_000)
        pass(2)
        assertAngle(180f)

        spin.skip(-5_000)
        pass(2)
        assertAngle(90f)

        spin.playing = true
        spin.at(60_000)
        pass(5)
        assertAngle(90f)
    }

    @Test
    fun `it only follows the finger while that seeks`() {
        spin.at(0)
        spin.playing = true
        spin.held = true
        pass(5)
        assertAngle(0f)

        spin.turnBy(45f)
        pass(1)
        assertAngle(45f)

        spin.at(10_000)
        spin.held = false
        spin.playing = false
        pass(1)
        assertAngle(180f)
    }

    @Test
    fun `spin down inertia coasts past pause point`() {
        val inertial = DiscSpin(spinDownMs = 1_000L) { record }.apply {
            visible = true
            allowed = true
        }
        inertial.at(0)
        inertial.playing = true
        pass(5)
        assertAngle(90f)

        inertial.playing = false
        pass(2)
        // 1,000ms coast at 20,000ms/turn = 18 degrees past 90f -> 108f
        assertAngle(108f)
    }
}
