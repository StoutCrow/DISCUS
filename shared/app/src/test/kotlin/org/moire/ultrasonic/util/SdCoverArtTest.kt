/*
 * SdCoverArtTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.moire.ultrasonic.imageloader.CoverArtRequest

class SdCoverArtTest {
    @get:Rule
    val folder = TemporaryFolder()

    @Test
    fun `folder image is found in any case and cover beats nothing`() {
        folder.newFile("track.mp3")
        folder.newFile("Cover.PNG")

        SdCoverArt.folderImage(folder.root)?.name shouldBeEqualTo "Cover.PNG"
    }

    @Test
    fun `folder jpg wins over cover jpg`() {
        folder.newFile("cover.jpg")
        folder.newFile("folder.jpg")

        SdCoverArt.folderImage(folder.root)?.name shouldBeEqualTo "folder.jpg"
    }

    @Test
    fun `no image means null so the placeholder shows`() {
        folder.newFile("track.mp3")

        SdCoverArt.folderImage(folder.root).shouldBeNull()
        SdCoverArt.folderImage(null).shouldBeNull()
    }

    @Test
    fun `decode cap only lowers the decoded size`() {
        CoverArtRequest("id", "key", 1200).decodeSize shouldBeEqualTo 1200
        CoverArtRequest("id", "key", 1200, decodeCap = 512).decodeSize shouldBeEqualTo 512
        CoverArtRequest("id", "key", 0, decodeCap = 512).decodeSize shouldBeEqualTo 512
        CoverArtRequest("id", "key", 300, decodeCap = 512).decodeSize shouldBeEqualTo 300
        CoverArtRequest("id", "key", 0).decodeSize shouldBeEqualTo 0
    }
}
