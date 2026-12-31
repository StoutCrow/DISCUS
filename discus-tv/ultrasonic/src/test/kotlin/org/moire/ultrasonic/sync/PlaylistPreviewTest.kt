/*
 * PlaylistPreviewTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.sync

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.moire.ultrasonic.playlist.PlaylistMerge
import org.moire.ultrasonic.playlist.PlaylistPlan
import org.moire.ultrasonic.playlist.PlaylistSyncAction

class PlaylistPreviewTest {
    private val base = listOf("a", "b")

    private fun plan(
        local: List<String> = base,
        remote: List<String> = base,
        name: String? = null,
        pending: Boolean = false
    ) = PlaylistPlan(1, 1, "9", PlaylistMerge.merge(base, local, remote), name, 0, pending)

    @Test
    fun `a playlist that stays the same is not listed`() {
        assertNull(PlaylistPreview.of("Mix", plan()))
    }

    @Test
    fun `changes on their way already are not listed again`() {
        assertNull(PlaylistPreview.of("Mix", plan(name = "New", pending = true)))
    }

    @Test
    fun `a song added on the device goes to the server`() {
        val preview = PlaylistPreview.of("Mix", plan(local = base + "c"))!!
        assertEquals(PlaylistSyncAction.PUSH, preview.action)
        assertEquals(1, preview.changes.added)
    }

    @Test
    fun `a new name alone is listed`() {
        assertEquals("New", PlaylistPreview.of("Mix", plan(name = "New"))?.newName)
    }
}
