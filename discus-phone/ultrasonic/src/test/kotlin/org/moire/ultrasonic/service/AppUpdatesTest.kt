/*
 * AppUpdatesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.io.IOException
import java.io.InputStream
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class AppUpdatesTest {
    private val files = mutableMapOf<String, ByteArray>()
    private var broken = false
    private val folder = object : UpdateFolder {
        override fun read(file: String) =
            if (broken) throw IOException("gone") else files[file]?.decodeToString()

        override fun size(file: String) = files[file]?.size?.toLong()
        override fun open(file: String): InputStream? = files[file]?.inputStream()
    }

    private fun updates(installed: Long = 100) =
        AppUpdates(installed, { folder }, Dispatchers.Unconfined)

    /** "new app" and its real checksum. */
    private fun offer(builtAt: Long = 200, content: String = "abc") {
        files["discus.apk"] = content.encodeToByteArray()
        files["update.json"] = (
            """{"file":"discus.apk","builtAt":$builtAt,"size":3,"sha256":"$ABC"}"""
            ).encodeToByteArray()
    }

    @Test
    fun `a newer version is offered`() = runTest {
        offer()
        val updates = updates().apply { look() }
        assertEquals(AppUpdate("discus.apk", 200, 3, ABC), updates.ready.value)
    }

    @Test
    fun `this version and older ones are not`() = runTest {
        offer(builtAt = 100)
        assertNull(updates().apply { look() }.ready.value)
        assertNull(updates(installed = 0).apply { look() }.ready.value)
    }

    @Test
    fun `a file that is still coming in or was changed is not`() = runTest {
        offer(content = "ab")
        assertNull(updates().apply { look() }.ready.value)
        offer(content = "abd")
        assertNull(updates().apply { look() }.ready.value)
        files.remove("discus.apk")
        assertNull(updates().apply { look() }.ready.value)
    }

    @Test
    fun `an empty folder, broken details and a lost folder are quiet`() = runTest {
        assertNull(updates().apply { look() }.ready.value)
        files["update.json"] = "{".encodeToByteArray()
        assertNull(updates().apply { look() }.ready.value)
        offer()
        val updates = updates().apply { look() }
        broken = true
        updates.look()
        assertNull(updates.ready.value)
        assertNull(AppUpdates(100, { null }, Dispatchers.Unconfined).apply { look() }.ready.value)
    }

    private companion object {
        const val ABC = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
    }
}
