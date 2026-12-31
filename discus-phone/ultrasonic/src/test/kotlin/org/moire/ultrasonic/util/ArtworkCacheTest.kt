/*
 * ArtworkCacheTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import java.io.File
import org.amshove.kluent.shouldBeEqualTo
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class ArtworkCacheTest {
    @get:Rule
    val folder = TemporaryFolder()

    private fun cover(name: String, bytes: Int, ageMs: Long): File = folder.newFile(name).also {
        it.writeBytes(ByteArray(bytes))
        it.setLastModified(System.currentTimeMillis() - ageMs)
    }

    @Test
    fun `under the cap nothing is deleted`() {
        cover("a", 100, 1000)
        ArtworkCache.trim(folder.root, maxBytes = 1000) shouldBeEqualTo 0
        folder.root.list()!!.size shouldBeEqualTo 1
    }

    @Test
    fun `the least recently used files go first until the folder fits`() {
        cover("old", 400, 30_000)
        cover("middle", 400, 20_000)
        cover("new", 400, 10_000)

        ArtworkCache.trim(folder.root, maxBytes = 800) shouldBeEqualTo 400
        folder.root.list()!!.sorted() shouldBeEqualTo listOf("middle", "new")
    }

    @Test
    fun `reading a file keeps it`() {
        val old = cover("old", 400, 30_000)
        cover("newer", 400, 10_000)
        ArtworkCache.touch(old)

        ArtworkCache.trim(folder.root, maxBytes = 400)
        folder.root.list()!!.toList() shouldBeEqualTo listOf("old")
    }

    @Test
    fun `a temp file of a write in progress survives`() {
        cover("busy.tmp", 900, 1000)
        cover("done", 100, 50_000)

        ArtworkCache.trim(folder.root, maxBytes = 500)
        folder.root.list()!!.toList() shouldBeEqualTo listOf("busy.tmp")
    }
}
