/*
 * AllSongs.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import timber.log.Timber

/** Every song of the library, on the server and on the phone, each once. */
class AllSongs(
    private val musicServiceFactory: MusicServiceFactory,
    private val unifiedLibrary: UnifiedLibraryRepository
) {
    /** Blocks; call it off the main thread. */
    fun load(): List<Track> =
        unifiedLibrary.withSdSongs(emptyList(), fromServer()).filterIsInstance<Track>()
            .filter { !it.isVideo }

    fun onServer(): List<Track> = fromServer().filterIsInstance<Track>().filter { !it.isVideo }

    @Suppress("TooGenericExceptionCaught") // the songs on the phone play without the server
    private fun fromServer(): List<MusicDirectory.Child> {
        val songs = LinkedHashMap<String, MusicDirectory.Child>()
        try {
            var offset = 0
            do {
                val before = songs.size
                val page = musicServiceFactory.getMusicService().getSongs(PAGE, offset)
                    .getChildren()
                page.forEach { songs.putIfAbsent(it.id, it) }
                offset += PAGE
                // A server that ignores the offset sends the same page again: stop there.
            } while (page.size == PAGE && songs.size > before)
        } catch (e: Exception) {
            Timber.w(e, "Only %d songs of the server could be listed", songs.size)
        }
        return songs.values.toList()
    }

    private companion object {
        const val PAGE = 500
    }
}
