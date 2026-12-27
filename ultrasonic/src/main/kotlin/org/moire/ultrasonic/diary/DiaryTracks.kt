/*
 * DiaryTracks.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.diary

import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.domain.SearchCriteria
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicService
import timber.log.Timber

/**
 * Finds the songs of an event on the server and on this phone. What is found is never saved:
 * libraries differ, so each device looks for itself.
 */
class DiaryTracks(
    /** Null without a server. */
    private val service: suspend () -> MusicService?,
    private val onPhone: () -> List<Track>,
    /** The song in a form that plays now, or null. */
    private val here: (Track) -> Track?
) {
    /** One for each of [songs]; null for those that aren't found. */
    suspend fun find(songs: List<DiarySong>, by: String?): List<Track?> {
        val phone by lazy(onPhone)
        return songs.map { song ->
            val artist = song.artist ?: by
            pick(song, artist, search(song))?.let(here) ?: pick(song, artist, phone)
        }
    }

    @Suppress("TooGenericExceptionCaught") // without the server the phone's own files are left
    private suspend fun search(song: DiarySong): List<Track> = try {
        service()?.search(SearchCriteria(song.title, 0, 0, RESULTS))?.songs.orEmpty()
    } catch (e: Exception) {
        Timber.i("The server was not asked for a song: %s", e.javaClass.simpleName)
        emptyList()
    }

    companion object {
        private const val RESULTS = 50

        /** By its number if that is the same song here, else by title and artist. */
        fun pick(song: DiarySong, artist: String?, all: List<Track>): Track? {
            val title = song.title.trim()
            all.find { it.id == song.trackId && it.title?.trim().equals(title, true) }
                ?.let { return it }
            if (artist.isNullOrBlank()) return null
            fun same(one: String?, other: String?) = Disc.plain(one) == Disc.plain(other)
            val named = all.filter { same(it.title, title) && same(it.artist, artist) }
            return named.find { song.album != null && same(it.album, song.album) }
                ?: named.firstOrNull()
        }
    }
}
