/*
 * PlayHistory.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.CoroutinePatterns

/**
 * What was listened to on this phone, from the server or its own files, online or not. It stays on
 * the phone unless the user shares it ([SharedHistory]). A song counts by the same rule as a
 * scrobble, and is written when it pauses or ends.
 */
@OptIn(ExperimentalCoroutinesApi::class)
class PlayHistory(
    private val dao: OverlayDao,
    private val selectedServer: () -> Int,
    val shared: SharedHistory,
    private val now: () -> Long = System::currentTimeMillis,
    // One at a time, so that the end of a song is never overwritten by an earlier pause.
    dispatcher: CoroutineDispatcher = Dispatchers.IO.limitedParallelism(1)
) : CoroutineScope by CoroutinePatterns.loggingScope(dispatcher) {
    constructor(dao: OverlayDao, servers: ActiveServerProvider, shared: SharedHistory) :
        this(dao, servers::getSelectedServerId, shared)

    private val tracker = ScrobbleTracker()
    private var current: Track? = null

    fun onTrackChanged(track: Track?, playing: Boolean) {
        save()
        current = track?.takeIf { !it.isVideo }
        val seconds = current?.duration?.toLong()
        tracker.start(current?.id, seconds?.let(TimeUnit.SECONDS::toMillis), now(), playing)
    }

    fun onPlayingChanged(playing: Boolean) {
        tracker.setPlaying(playing, now())
        if (!playing) save()
    }

    fun onSpeedChanged(speed: Float) = tracker.setSpeed(speed, now())

    private fun save() {
        record(current ?: return, tracker.startedAtMs, tracker.playedMs(now()))
    }

    /** Writes this play, or writes it again with the time it has now, if it counts. */
    fun record(track: Track, startedAt: Long, playedMs: Long) {
        val length = track.duration?.toLong()?.let(TimeUnit.SECONDS::toMillis)
        if (!ScrobbleRules.shouldSubmit(playedMs, length)) return
        val row = track.toPlay(startedAt, playedMs)
        launch {
            dao.putPlay(row)
            shared.onPlayed()
        }
    }

    /** Those of the other devices too, if they are shared. */
    fun since(time: Long): Flow<List<PlayRow>> =
        combine(dao.playsSince(time), shared.state) { mine, others ->
            mine + others.plays.filter { it.startedAt >= time }
        }

    fun clear() {
        launch {
            dao.clearPlays()
            shared.onPlayed()
        }
    }

    private fun Track.toPlay(startedAt: Long, playedMs: Long) = PlayRow(
        startedAt = startedAt,
        trackKey = trackKey(this),
        trackId = id,
        serverId = if (serverId > 0 || isSdTrackId(id)) serverId else selectedServer(),
        title = title,
        artist = artist,
        artistId = artistId,
        album = album,
        albumId = albumId,
        parent = parent,
        coverArt = coverArt,
        path = path,
        suffix = suffix,
        durationSec = duration,
        playedMs = playedMs
    )
}

fun PlayRow.toTrack() = Track(
    id = trackId,
    serverId = serverId,
    title = title,
    artist = artist,
    artistId = artistId,
    album = album,
    albumId = albumId,
    parent = parent,
    coverArt = coverArt,
    path = path,
    suffix = suffix,
    duration = durationSec
)

/** What stands out in a stretch of the history. */
class ListeningStats(plays: List<PlayRow>) {
    /** Something that was played, by its latest [play]. */
    class Top(val play: PlayRow, val plays: Int, val playedMs: Long)

    val songs = plays.size
    val playedMs = plays.sumOf { it.playedMs }
    val topSongs = top(plays) { it.trackKey }
    val topArtists = top(plays.filter { !it.artist.isNullOrBlank() }) {
        it.artist?.trim()?.lowercase()
    }

    /** Each song once, the last one played first. */
    val recent = plays.sortedByDescending { it.startedAt }.distinctBy { it.trackKey }

    private fun top(plays: List<PlayRow>, key: (PlayRow) -> String?) = plays.groupBy(key).values
        .map { all -> Top(all.maxBy { it.startedAt }, all.size, all.sumOf { it.playedMs }) }
        .sortedWith(compareByDescending<Top> { it.plays }.thenByDescending { it.playedMs })
}
