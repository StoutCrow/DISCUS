/*
 * DiscPlayer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.os.SystemClock
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Track

/**
 * The disc on the user's own player that the app follows, with or without its page on screen.
 * What was heard goes into the listening history and to the server as if the app had played it.
 * For the main thread only.
 */
class DiscPlayer(
    private val sides: DiscSides,
    private val reports: Reports,
    private val pauseMusic: suspend () -> Unit,
    private val scope: CoroutineScope,
    private val clock: Clock = Clock()
) : DiscSession.Listener {
    /** Where the plays go: the first may get a play again with more time, the second only once. */
    class Reports(
        val history: (track: Track, startedAt: Long, playedMs: Long) -> Unit,
        val server: (track: Track, startedAt: Long) -> Unit
    )

    /** [sinceBoot] goes on while the phone sleeps. */
    class Clock(
        val sinceBoot: () -> Long = SystemClock::elapsedRealtime,
        val time: () -> Long = System::currentTimeMillis
    )

    data class Now(
        val songs: List<DiscSong>,
        val index: Int,
        val positionMs: Long,
        val running: Boolean,
        val waiting: Boolean,
        val finished: Boolean,
        /** It was paused because the phone slept. */
        val slept: Boolean
    ) {
        val song get() = songs[index]
        val hasNext get() = !waiting && index + 1 < songs.size && songs[index + 1].side == song.side

        /** Another side may start on this one: nothing is known to come after it. */
        val mayEnd get() = !waiting && song.side == songs.last().side
        val sides get() = songs.last().side + 1
    }

    var disc: Disc? = null
        private set
    var album: Album? = null
        private set
    private var session: DiscSession? = null
    private var ticking: Job? = null
    private var lastTick = 0L
    private var slept = false
    private val mutableState = MutableStateFlow<Now?>(null)

    /** Null while the songs of the disc are not there yet. */
    val state: StateFlow<Now?> = mutableState

    /** Puts another disc on; the one that is on already stays where it is. */
    fun choose(disc: Disc, album: Album) {
        if (this.disc?.key == disc.key && this.album?.id == album.id) return
        hold()
        this.disc = disc
        this.album = album
        session = null
        show()
    }

    fun setSongs(tracks: List<Track>) {
        val on = disc ?: return
        if (session != null || tracks.isEmpty()) return
        session = DiscSession(sides.songsOf(on, tracks), this)
        show()
    }

    /** The user hears the first note of this song. */
    fun start(song: Int) = run {
        start(song, clock.time())
    }

    fun resume() = run { resume() }

    fun next() = run { next(clock.time()) }

    private fun run(block: DiscSession.() -> Unit) {
        val on = session ?: return
        tick()
        on.block()
        slept = false
        lastTick = clock.sinceBoot()
        show()
        if (!on.running) return
        scope.launch { pauseMusic() }
        if (ticking?.isActive == true) return
        ticking = scope.launch {
            while (on === session && on.running) {
                delay(TICK_MS)
                tick()
                show()
            }
        }
    }

    fun hold() {
        val on = session?.takeIf { it.running } ?: return
        tick()
        on.hold()
        show()
    }

    fun shift(byMs: Long) {
        tick()
        session?.shift(byMs, clock.time())
        show()
    }

    /** The side ran out here; that is kept for the next time. */
    fun endSide() {
        val on = session ?: return
        tick()
        if (on.endSide()) disc?.let { sides.keep(it, on.songs) }
        show()
    }

    /** All songs are on one side again, until the user says where it ends. */
    fun forgetSides() {
        val on = session?.takeIf { it.waiting } ?: return
        val songs = on.songs.map { it.copy(side = 0) }
        disc?.let { sides.keep(it, songs) }
        session = DiscSession(songs, this)
        show()
    }

    fun positionMs(): Long {
        tick()
        return session?.positionMs ?: 0
    }

    private fun tick() {
        val on = session?.takeIf { it.running } ?: return
        val now = clock.sinceBoot()
        val passed = now - lastTick
        lastTick = now
        if (!on.tick(passed, clock.time())) slept = true
    }

    private fun show() {
        mutableState.value = session?.run {
            Now(songs, index, positionMs, running, waiting, finished, slept)
        }
    }

    override fun onCounted(play: DiscPlay) {
        reports.server(play.song.track, play.startedAt)
        // Also now, so that it is not lost if the app ends before the song does.
        onRested(play)
    }

    override fun onRested(play: DiscPlay) =
        reports.history(play.song.track, play.startedAt, play.playedMs)

    private companion object {
        const val TICK_MS = 500L
    }
}
