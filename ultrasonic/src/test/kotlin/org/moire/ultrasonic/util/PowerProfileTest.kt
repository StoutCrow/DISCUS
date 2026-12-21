/*
 * PowerProfileTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.util.PowerProfile.BALANCED
import org.moire.ultrasonic.util.PowerProfile.BATTERY_SAVER
import org.moire.ultrasonic.util.PowerProfile.PERFORMANCE

class PowerProfileTest {
    // Each numeric budget row and whether a larger value is cheaper.
    private val rows: List<Pair<String, (PowerBudget) -> Long>> = listOf(
        "minProgressIntervalMs" to { b -> b.minProgressIntervalMs },
        "minLyricsTickMs" to { b -> b.minLyricsTickMs },
        "crossfadeStepMs" to { b -> b.crossfadeStepMs },
        "searchDebounceMs" to { b -> b.searchDebounceMs },
        "stateWriteMs" to { b -> b.stateWriteMs },
        "reconcileIntervalHours" to { b -> b.reconcileIntervalHours.toLong() },
        // Smaller is cheaper: negate so every row reads "larger is cheaper".
        "maxCoverPx" to { b -> -b.maxCoverPx.toLong() },
        "thumbPx" to { b -> -b.thumbPx.toLong() },
        "coverPrefetch" to { b -> -b.coverPrefetch.toLong() },
        "maxParallelDownloads" to { b -> -b.maxParallelDownloads.toLong() },
        "animations" to { b -> if (b.animations) 0L else 1L }
    )

    @Test
    fun `every row is monotonic, saver at most balanced at most performance in cost`() {
        rows.forEach { (name, cost) ->
            val perf = cost(PERFORMANCE.budget)
            val balanced = cost(BALANCED.budget)
            val saver = cost(BATTERY_SAVER.budget)
            check(perf <= balanced && balanced <= saver) { "$name is not monotonic" }
        }
    }

    @Test
    fun `entry order is cost order`() {
        (PERFORMANCE < BALANCED).shouldBeTrue()
        (BALANCED < BATTERY_SAVER).shouldBeTrue()
        maxOf(PERFORMANCE, BATTERY_SAVER) shouldBeEqualTo BATTERY_SAVER
    }

    @Test
    fun `balanced and performance leave both modes exactly as today`() {
        UiMode.entries.forEach { mode ->
            mode.profile.cappedBy(BALANCED.budget) shouldBeEqualTo mode.profile
            mode.profile.cappedBy(PERFORMANCE.budget) shouldBeEqualTo mode.profile
        }
    }

    @Test
    fun `battery saver keeps complex layout and colour but drops motion and slows timers`() {
        val complex = UiMode.COMPLEX.profile.cappedBy(BATTERY_SAVER.budget)
        complex.coverColors.shouldBeTrue()
        complex.rowThumbnails.shouldBeTrue()
        complex.lyricsLargeType.shouldBeTrue()
        complex.animations.shouldBeFalse()
        complex.maxCoverPx shouldBeEqualTo 512
        complex.progressIntervalMs shouldBeEqualTo 1000L
        complex.lyricsTickMs shouldBeEqualTo 500L
    }

    @Test
    fun `a profile never adds what simple removed`() {
        PowerProfile.entries.forEach { profile ->
            val simple = UiMode.SIMPLE.profile.cappedBy(profile.budget)
            simple.animations.shouldBeFalse()
            simple.coverColors.shouldBeFalse()
            simple.rowThumbnails.shouldBeFalse()
            (simple.maxCoverPx <= UiMode.SIMPLE.profile.maxCoverPx).shouldBeTrue()
            (simple.progressIntervalMs >= UiMode.SIMPLE.profile.progressIntervalMs).shouldBeTrue()
        }
    }

    @Test
    fun `unknown or missing profile reads as balanced`() {
        PowerProfile.parse(null) shouldBeEqualTo BALANCED
        PowerProfile.parse("turbo") shouldBeEqualTo BALANCED
        PowerProfile.entries.forEach { PowerProfile.parse(it.key) shouldBeEqualTo it }
    }
}
