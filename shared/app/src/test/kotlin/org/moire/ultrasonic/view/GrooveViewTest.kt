/*
 * GrooveViewTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import java.util.concurrent.TimeUnit
import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.view.GrooveView.Progress
import org.robolectric.RobolectricTestRunner
import org.robolectric.shadows.ShadowLooper

@RunWith(RobolectricTestRunner::class)
class GrooveViewTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()

    private fun idle(ms: Long) = ShadowLooper.idleMainLooper(ms, TimeUnit.MILLISECONDS)

    @Test
    fun `fraction is clamped and unknown duration is empty`() {
        GrooveView.fractionOf(null) shouldBeEqualTo 0f
        GrooveView.fractionOf(Progress(10, 0, true)) shouldBeEqualTo 0f
        GrooveView.fractionOf(Progress(-5, 100, true)) shouldBeEqualTo 0f
        GrooveView.fractionOf(Progress(25, 100, true)) shouldBeEqualTo 0.25f
        GrooveView.fractionOf(Progress(500, 100, true)) shouldBeEqualTo 1f
    }

    @Test
    fun `ticks at its rate only while visible and playing`() {
        var reads = 0
        var playing = true
        val view = GrooveView(context).apply {
            tickMs = 1000
            source = {
                reads++
                Progress(30_000, 60_000, playing)
            }
        }

        // Not on screen: one read, no timer.
        view.refresh()
        idle(5_000)
        reads shouldBeEqualTo 1

        view.onVisibilityAggregated(true)
        reads shouldBeEqualTo 2
        idle(3_000)
        reads shouldBeEqualTo 5
        view.fraction shouldBeEqualTo 0.5f

        // Paused: the next tick sees it and the timer stops.
        playing = false
        idle(1_000)
        reads shouldBeEqualTo 6
        idle(10_000)
        reads shouldBeEqualTo 6

        // Played again: the caller refreshes and it ticks at the new rate.
        playing = true
        view.tickMs = 500
        view.refresh()
        idle(1_000)
        reads shouldBeEqualTo 9

        // Hidden or in the background: nothing more.
        view.onVisibilityAggregated(false)
        val afterHide = reads
        idle(10_000)
        reads shouldBeEqualTo afterHide
    }
}
