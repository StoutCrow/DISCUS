/*
 * HandoffTracks.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import androidx.media3.common.MediaItem
import kotlin.math.abs
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.data.toTrack
import org.moire.ultrasonic.domain.SearchCriteria
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.util.toTrack
import timber.log.Timber

/** Turns songs into words that another device can find them by, and back. Off the main thread. */
class HandoffTracks(
    private val server: () -> Int,
    private val service: suspend (serverId: Int) -> MusicService,
    private val onServer: (path: String, serverId: Int) -> String?,
    private val copies: PhoneCopies,
    /** The song in a form that plays now, or null. */
    private val here: (Track) -> Track?
) {
    fun describe(items: List<MediaItem>): List<HandoffSong> {
        val server = server()
        return items.map { item ->
            val track = item.toTrack()
            HandoffSong(
                trackId = serverId(track, server),
                mbid = track.musicBrainzId,
                title = track.title.orEmpty(),
                artist = track.artist,
                album = track.album,
                durationSec = track.duration
            )
        }
    }

    private fun serverId(track: Track, server: Int): String? = when {
        isSdTrackId(track.id) -> track.path?.let { onServer(it, server) }
        track.serverId < 1 || track.serverId == server -> track.id
        else -> null
    }

    suspend fun find(songs: List<HandoffSong>): List<Track?> =
        find(LinkMessage.Handoff("", songs, 0, 0, false, LinkMessage.Repeat.OFF))

    /** One for each song sent; null for those this phone can't play. */
    suspend fun find(handoff: LinkMessage.Handoff): List<Track?> {
        val current = handoff.songs[handoff.index]
        val matched = search(current)
        // Its number means the same song here, so the other numbers come from this server too.
        // If the current song has none, another one tells.
        val sameServer = if (current.trackId != null) {
            matched?.id == current.trackId
        } else {
            handoff.songs.firstOrNull { it.trackId != null }
                ?.let { search(it)?.id == it.trackId } == true
        }
        return handoff.songs.mapIndexed { index, song ->
            val fromServer = when {
                index == handoff.index && matched != null -> matched
                sameServer && song.trackId != null -> song.toTrack(song.trackId)
                else -> null
            }
            fromServer?.let(here) ?: onPhone(song)
        }
    }

    @Suppress("TooGenericExceptionCaught") // without the server the phone's own files are left
    private suspend fun search(song: HandoffSong): Track? {
        val id = server()
        if (id < 1 || song.title.isBlank()) return null
        val found = try {
            service(id).search(SearchCriteria(song.title, 0, 0, RESULTS))?.songs.orEmpty()
        } catch (e: Exception) {
            Timber.i("The server was not asked for a song: %s", e.javaClass.simpleName)
            emptyList()
        }
        val named = found.filter { sortKey(it.title) == sortKey(song.title) }
        return named.find { it.id == song.trackId }
            ?: named.find { song.mbid != null && it.musicBrainzId == song.mbid }
            ?: named.find { isSame(song, it) }
    }

    private fun isSame(song: HandoffSong, track: Track): Boolean {
        val length = song.durationSec
        val near = length == null || track.duration?.let { abs(it - length) <= NEAR_S } ?: true
        return near && sortKey(track.artist) == sortKey(song.artist) &&
            sortKey(track.album) == sortKey(song.album)
    }

    private fun onPhone(song: HandoffSong): Track? =
        copies.copy(PhoneCopies.keyOf(song.toTrack("")))?.toTrack()

    private fun HandoffSong.toTrack(id: String) = Track(
        id = id,
        serverId = server(),
        title = title,
        artist = artist,
        album = album,
        duration = durationSec,
        // The server also gives a song's cover for the song's own number.
        coverArt = id,
        musicBrainzId = mbid
    )

    private companion object {
        const val RESULTS = 50
        const val NEAR_S = 3
    }
}
