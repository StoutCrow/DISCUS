/*
 * CrossfadePlannerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.domain.Track

class CrossfadePlannerTest {
    private fun track(
        id: String,
        albumId: String? = null,
        album: String? = null,
        artist: String? = "A"
    ) = Track(id = id, albumId = albumId, album = album, artist = artist)

    @Test
    fun `same album never fades`() {
        CrossfadePlanner.shouldFade(track("1", "x"), track("2", "x")).shouldBeFalse()
        CrossfadePlanner.shouldFade(
            track("1", album = "Abbey Road"),
            track("2", album = " abbey road ")
        ).shouldBeFalse()
    }

    @Test
    fun `different albums fade, unknown neighbours do not`() {
        CrossfadePlanner.shouldFade(track("1", "x"), track("2", "y")).shouldBeTrue()
        CrossfadePlanner.shouldFade(
            track("1", album = "One"),
            track("2", album = "Two")
        ).shouldBeTrue()
        CrossfadePlanner.shouldFade(track("1", "x"), null).shouldBeFalse()
        // The same album name by another artist is another album.
        CrossfadePlanner.shouldFade(
            track("1", album = "Greatest Hits", artist = "A"),
            track("2", album = "Greatest Hits", artist = "B")
        ).shouldBeTrue()
    }

    @Test
    fun `fade length is half the setting on each side`() {
        CrossfadePlanner.fadeHalfMs(0) shouldBeEqualTo 0L
        CrossfadePlanner.fadeHalfMs(6) shouldBeEqualTo 3_000L
        CrossfadePlanner.fadeHalfMs(99) shouldBeEqualTo 6_000L
    }

    @Test
    fun `volume factor ramps down at the end and up at the start`() {
        // 6 s setting: 3 s on each side.
        CrossfadePlanner.factor(10_000, 200_000, 6, fadeIn = true, fadeOut = true) shouldBeEqualTo
            1f
        CrossfadePlanner.factor(198_500, 200_000, 6, fadeIn = true, fadeOut = true) shouldBeEqualTo
            0.5f
        CrossfadePlanner.factor(1_500, 200_000, 6, fadeIn = true, fadeOut = true) shouldBeEqualTo
            0.5f
        CrossfadePlanner.factor(0, 200_000, 6, fadeIn = true, fadeOut = false) shouldBeEqualTo 0f
        // Off, or no neighbour of another album: untouched.
        CrossfadePlanner.factor(199_900, 200_000, 0, fadeIn = true, fadeOut = true) shouldBeEqualTo
            1f
        CrossfadePlanner.factor(
            199_900,
            200_000,
            6,
            fadeIn = false,
            fadeOut = false
        ) shouldBeEqualTo
            1f
        CrossfadePlanner.factor(199_900, null, 6, fadeIn = false, fadeOut = true) shouldBeEqualTo 1f
    }
}
