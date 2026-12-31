/*
 * DefaultCoverDrawableTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class DefaultCoverDrawableTest {
    @Test
    fun `same album and artist always produce the same kind and palette`() {
        val first = DefaultCoverDrawable.resolveSpec("Kind of Blue", "Miles Davis")
        val second = DefaultCoverDrawable.resolveSpec("  kind of blue ", "MILES DAVIS")

        assertEquals(first.key, second.key)
        assertEquals(first.hash, second.hash)
        assertEquals(first.kind, second.kind)
        assertEquals(first.palette, second.palette)
    }

    @Test
    fun `falls back to title and artist when album is blank`() {
        val spec = DefaultCoverDrawable.resolveSpec("   ", "Boards of Canada", "Roygbiv")

        assertEquals("roygbiv|boards of canada", spec.key)
        assertTrue(spec.kind in DefaultCoverDrawable.MediaKind.entries)
        assertTrue(spec.palette in DefaultCoverDrawable.PALETTES)
    }

    @Test
    fun `handles empty metadata without failing`() {
        val spec = DefaultCoverDrawable.resolveSpec(null, null, null)

        assertEquals("|", spec.key)
        assertTrue(spec.kind in DefaultCoverDrawable.MediaKind.entries)
        assertTrue(spec.palette in DefaultCoverDrawable.PALETTES)
        assertNotEquals(0, spec.palette.background)
        assertNotEquals(0, spec.palette.accent)
        assertNotEquals(0, spec.palette.secondary)
    }

    @Test
    fun `fnv1a32 matches known reference vector`() {
        // Standard FNV-1a 32-bit offset basis for empty input
        assertEquals(0x811c9dc5.toInt(), DefaultCoverDrawable.fnv1a32(""))
        assertEquals(0xe40c292c.toInt(), DefaultCoverDrawable.fnv1a32("a"))
    }

    @Test
    fun `diverse inputs cover all media kinds and multiple palettes`() {
        val specs = (1..64).map { index ->
            DefaultCoverDrawable.resolveSpec("Album $index", "Artist $index")
        }

        val kinds = specs.map { it.kind }.toSet()
        val palettes = specs.map { it.palette }.toSet()

        assertEquals(DefaultCoverDrawable.MediaKind.entries.toSet(), kinds)
        assertEquals(8, DefaultCoverDrawable.PALETTES.size)
        assertTrue(palettes.size >= 6)
    }
}
