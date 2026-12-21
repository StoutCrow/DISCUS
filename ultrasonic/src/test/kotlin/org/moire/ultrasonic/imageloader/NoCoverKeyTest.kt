/*
 * NoCoverKeyTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.imageloader

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldNotBeEqualTo
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class NoCoverKeyTest {
    @get:Rule
    val folder = TemporaryFolder()

    @Test
    fun `key is stable while nothing changes`() {
        val song = folder.newFile("song.mp3")
        CoverArtFetcher.noCoverKey(song.path) shouldBeEqualTo CoverArtFetcher.noCoverKey(song.path)
    }

    @Test
    fun `a folder image dropped next to the song gives a new key`() {
        val song = folder.newFile("song.mp3")
        folder.root.setLastModified(1_000_000L)
        val before = CoverArtFetcher.noCoverKey(song.path)

        folder.newFile("folder.jpg")
        folder.root.setLastModified(2_000_000L)

        CoverArtFetcher.noCoverKey(song.path) shouldNotBeEqualTo before
    }

    @Test
    fun `retagging the song gives a new key`() {
        val song = folder.newFile("song.mp3")
        song.setLastModified(1_000_000L)
        val before = CoverArtFetcher.noCoverKey(song.path)
        song.setLastModified(2_000_000L)
        CoverArtFetcher.noCoverKey(song.path) shouldNotBeEqualTo before
    }
}
