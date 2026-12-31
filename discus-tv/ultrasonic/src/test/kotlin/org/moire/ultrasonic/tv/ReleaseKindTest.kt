/*
 * ReleaseKindTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.domain.Album

class ReleaseKindTest {
    @Test
    fun `classifies by track count and duration thresholds`() {
        ReleaseKind.classify(trackCount = 1, durationSeconds = 210) shouldBeEqualTo ReleaseKind.SINGLE
        ReleaseKind.classify(trackCount = 2, durationSeconds = 400) shouldBeEqualTo ReleaseKind.SINGLE
        ReleaseKind.classify(trackCount = 3, durationSeconds = 700) shouldBeEqualTo ReleaseKind.EP
        ReleaseKind.classify(trackCount = 6, durationSeconds = 1799) shouldBeEqualTo ReleaseKind.EP
        ReleaseKind.classify(trackCount = 7, durationSeconds = 1900) shouldBeEqualTo ReleaseKind.ALBUM
        ReleaseKind.classify(trackCount = null, durationSeconds = 1200) shouldBeEqualTo ReleaseKind.EP
    }

    @Test
    fun `explicit release type tag overrides track count and duration`() {
        ReleaseKind.classify(
            trackCount = 10,
            durationSeconds = 2400,
            releaseType = "EP"
        ) shouldBeEqualTo ReleaseKind.EP

        ReleaseKind.classify(
            trackCount = 4,
            durationSeconds = 900,
            releaseType = "Album"
        ) shouldBeEqualTo ReleaseKind.ALBUM

        ReleaseKind.classify(
            trackCount = 5,
            durationSeconds = 1100,
            releaseType = "Single"
        ) shouldBeEqualTo ReleaseKind.SINGLE

        ReleaseKind.classify(
            trackCount = 12,
            durationSeconds = 3600,
            releaseType = "Live"
        ) shouldBeEqualTo ReleaseKind.LIVE

        ReleaseKind.classify(
            trackCount = 18,
            durationSeconds = 4200,
            releaseType = "Compilation"
        ) shouldBeEqualTo ReleaseKind.COMPILATION
    }

    @Test
    fun `title and genre hints classify EP, Single, Live, and Compilation`() {
        ReleaseKind.of(Album(id = "1", title = "Midnight (EP)", songCount = 8)) shouldBeEqualTo ReleaseKind.EP
        ReleaseKind.of(Album(id = "2", title = "Starlight - Single", songCount = 3)) shouldBeEqualTo ReleaseKind.SINGLE
        ReleaseKind.of(Album(id = "3", title = "Live at Budokan", songCount = 12)) shouldBeEqualTo ReleaseKind.LIVE
        ReleaseKind.of(Album(id = "4", title = "Greatest Hits", songCount = 16)) shouldBeEqualTo ReleaseKind.COMPILATION
    }

    @Test
    fun `badgeLabel returns null for Album and label for EP or Single`() {
        ReleaseKind.ALBUM.badgeLabel.shouldBeNull()
        ReleaseKind.EP.badgeLabel shouldBeEqualTo "EP"
        ReleaseKind.SINGLE.badgeLabel shouldBeEqualTo "Single"
        ReleaseKind.LIVE.badgeLabel shouldBeEqualTo "Live"
        ReleaseKind.COMPILATION.badgeLabel shouldBeEqualTo "Compilation"
    }

    @Test
    fun `ReleaseFilter matches expected ReleaseKinds`() {
        ReleaseFilter.ALL.matches(ReleaseKind.ALBUM).shouldBeTrue()
        ReleaseFilter.ALL.matches(ReleaseKind.EP).shouldBeTrue()
        ReleaseFilter.ALL.matches(ReleaseKind.SINGLE).shouldBeTrue()

        ReleaseFilter.ALBUMS.matches(ReleaseKind.ALBUM).shouldBeTrue()
        ReleaseFilter.ALBUMS.matches(ReleaseKind.LIVE).shouldBeTrue()
        ReleaseFilter.ALBUMS.matches(ReleaseKind.COMPILATION).shouldBeTrue()
        ReleaseFilter.ALBUMS.matches(ReleaseKind.EP).shouldBeFalse()
        ReleaseFilter.ALBUMS.matches(ReleaseKind.SINGLE).shouldBeFalse()

        ReleaseFilter.EPS.matches(ReleaseKind.EP).shouldBeTrue()
        ReleaseFilter.EPS.matches(ReleaseKind.ALBUM).shouldBeFalse()

        ReleaseFilter.SINGLES.matches(ReleaseKind.SINGLE).shouldBeTrue()
        ReleaseFilter.SINGLES.matches(ReleaseKind.EP).shouldBeFalse()
    }
}
