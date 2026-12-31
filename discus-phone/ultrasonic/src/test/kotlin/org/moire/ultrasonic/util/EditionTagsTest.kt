/*
 * EditionTagsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.ReplayGainType
import org.moire.ultrasonic.service.resolveReplayGainType

class EditionTagsTest {

    @Test
    fun `detects edition tags from album, title, path, and edition note`() {
        EditionTags.detect(album = "OK Computer (Remastered)") shouldBeEqualTo listOf(EditionTag.REMASTER)
        EditionTags.detect(album = "Stop Making Sense (Live at the Pantages)") shouldBeEqualTo
            listOf(EditionTag.LIVE)
        EditionTags.detect(path = "/music/Kind of Blue [24-96 Vinyl Rip]/01.flac") shouldBeEqualTo
            listOf(EditionTag.VINYL_RIP)
        EditionTags.detect(editionNote = "1st Pressing") shouldBeEqualTo listOf(EditionTag.ORIGINAL)
    }

    @Test
    fun `does not false positive on words like live forever or alive`() {
        EditionTags.detect(title = "Live Forever", album = "Definitely Maybe") shouldBeEqualTo emptyList()
        EditionTags.detect(title = "Stayin' Alive") shouldBeEqualTo emptyList()
    }

    @Test
    fun `badges surfaces original fallback only when artist intent is enabled`() {
        EditionTags.badges(emptyList(), artistIntent = false, includeOriginalFallback = true) shouldBeEqualTo
            emptyList()
        EditionTags.badges(emptyList(), artistIntent = true, includeOriginalFallback = true) shouldBeEqualTo
            listOf("Original")
        EditionTags.badges(
            listOf(EditionTag.REMASTER),
            artistIntent = true,
            includeOriginalFallback = true
        ) shouldBeEqualTo listOf("Remaster")
    }

    @Test
    fun `artist intent prefers album gain over track or disabled replaygain`() {
        resolveReplayGainType(
            mode = "disabled",
            artistIntent = true,
            isSingleAlbum = false,
            disabledKey = "disabled",
            dynamicKey = "dynamic",
            preferTrackKey = "prefer_track",
            preferAlbumKey = "prefer_album",
            trackOnlyKey = "track_only",
            albumOnlyKey = "album_only"
        ) shouldBeEqualTo ReplayGainType.AlbumGainWithFallback

        resolveReplayGainType(
            mode = "album_only",
            artistIntent = true,
            isSingleAlbum = false,
            disabledKey = "disabled",
            dynamicKey = "dynamic",
            preferTrackKey = "prefer_track",
            preferAlbumKey = "prefer_album",
            trackOnlyKey = "track_only",
            albumOnlyKey = "album_only"
        ) shouldBeEqualTo ReplayGainType.AlbumGain

        resolveReplayGainType(
            mode = "disabled",
            artistIntent = false,
            isSingleAlbum = true,
            disabledKey = "disabled",
            dynamicKey = "dynamic",
            preferTrackKey = "prefer_track",
            preferAlbumKey = "prefer_album",
            trackOnlyKey = "track_only",
            albumOnlyKey = "album_only"
        ) shouldBeEqualTo null
    }

    @Test
    fun `ultrasonic 2009 accent maps to classic overlay`() {
        ThemeSettings.accentOverlay("ultrasonic_2009") shouldBeEqualTo R.style.Accent_Ultrasonic2009
    }
}
