/*
 * DiscSession.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.ScrobbleRules

/** A song on a real disc. Sides count from 0. */
data class DiscSong(val track: Track, val side: Int) {
    /** 0 when it is unknown. */
    val lengthMs: Long get() = (track.duration ?: 0) * MS

    private companion object {
        const val MS = 1000L
    }
}

/** One time a song is heard from a disc. */
class DiscPlay(val song: DiscSong, val startedAt: Long) {
    var playedMs = 0L
        private set
    var counts = false
        private set

    /** True once, when the song was heard for long enough. */
    fun add(ms: Long): Boolean {
        playedMs += ms
        if (counts) return false
        counts = ScrobbleRules.shouldSubmit(playedMs, song.lengthMs)
        return counts
    }
}

/**
 * Follows a disc on the user's own player by the clock, by the rules that Disctop has in
 * docs/real-discs.md. It makes no sound. The caller passes the time in, always on one thread.
 */
class DiscSession(songs: List<DiscSong>, private val listener: Listener) {
    interface Listener {
        /** A play that has just counted; once for each play. */
        fun onCounted(play: DiscPlay)

        /** A play paused or left: its time played is right as of now. */
        fun onRested(play: DiscPlay)
    }

    var songs = songs
        private set

    /** The song under the needle, or the one to start next while [waiting]. */
    var index = 0
        private set
    var positionMs = 0L
        private set
    var running = false
        private set

    /** Not started, or a side is over: a song has to be started. */
    var waiting = true
        private set

    /** The last side was played to its end. */
    var finished = false
        private set

    private var plays = mutableMapOf<Int, DiscPlay>()
    private var pickedFrom: Pair<Int, DiscPlay>? = null
    private var sincePickMs = 0L

    val hasNext get() = !waiting && index + 1 < songs.size && sameSide(index + 1)

    /** The user hears the first note of this song. */
    fun start(song: Int, now: Long) {
        val before = if (waiting) null else plays[index]
        if (before == null || song != index) {
            rest()
            // Another song picked by mistake: the play goes on.
            val back = pickedFrom?.takeIf { !waiting && it.first == song }
                ?.takeIf { sincePickMs < MISTAKE_MS }
            plays = mutableMapOf()
            back?.let { plays[song] = it.second }
            pickedFrom = before?.let { index to it }
            sincePickMs = 0
        }
        waiting = false
        finished = false
        running = true
        positionMs = 0
        enter(song, now)
    }

    fun hold() {
        if (!running) return
        rest()
        running = false
    }

    fun resume() {
        running = !waiting
    }

    /**
     * Moves the place, over the edge of a song where needed but never off this side. Time played
     * stays as it is.
     */
    fun shift(byMs: Long, now: Long) {
        if (waiting) return
        var to = positionMs + byMs
        var song = index
        while (to < 0) {
            val before = songs.getOrNull(song - 1)?.takeIf { it.side == songs[index].side }
            if (before == null || before.lengthMs <= 0) break
            to += before.lengthMs
            song--
        }
        while (songs[song].lengthMs in 1..to && song + 1 < songs.size && sameSide(song + 1)) {
            to -= songs[song++].lengthMs
        }
        val length = songs[song].lengthMs
        positionMs = to.coerceIn(0, if (length > 0) length else Long.MAX_VALUE)
        if (song == index) return
        rest()
        enter(song, now)
    }

    /** The next song on this side starts now. */
    fun next(now: Long) {
        if (!hasNext) return
        rest()
        positionMs = 0
        running = true
        enter(index + 1, now)
    }

    /**
     * The side ran out here, for a disc whose sides are not known. The clock may already be a
     * little way into the first song of the next side. False when nothing is left for another.
     */
    fun endSide(): Boolean {
        if (waiting) return false
        val length = songs[index].lengthMs
        val early = positionMs < if (length > 0) length / 2 else EARLY_MS
        val first = if (early && index > 0 && sameSide(index - 1)) index else index + 1
        rest()
        if (first >= songs.size) {
            over(index)
            return false
        }
        if (sameSide(first)) {
            songs = songs.mapIndexed { i, old ->
                if (i < first) old else old.copy(side = old.side + 1)
            }
        }
        over(first - 1)
        return true
    }

    /** Time that has passed. False when it was too long to believe: the disc is paused then. */
    fun tick(passedMs: Long, now: Long): Boolean {
        if (!running || passedMs <= 0) return true
        if (passedMs > ASLEEP_MS) {
            hold()
            return false
        }
        sincePickMs += passedMs
        var left = passedMs
        while (left > 0 && running) left = play(left, now)
        return true
    }

    /** Plays on to the end of the song at most; gives back what is left of [ms]. */
    private fun play(ms: Long, now: Long): Long {
        val length = songs[index].lengthMs
        val step = if (length > 0) minOf(length - positionMs, ms) else ms
        val play = plays.getValue(index)
        if (step > 0 && play.add(step)) listener.onCounted(play)
        positionMs += step
        val left = ms - step
        if (length <= 0 || positionMs < length) return left
        rest()
        if (hasNext) {
            positionMs = 0
            enter(index + 1, now - left)
        } else {
            over(index)
        }
        return left
    }

    /** The side is over after this song; the next one waits to be started. */
    private fun over(last: Int) {
        finished = last + 1 >= songs.size
        index = if (finished) 0 else last + 1
        positionMs = 0
        running = false
        waiting = true
    }

    private fun sameSide(song: Int) = songs[song].side == songs[index].side

    private fun enter(song: Int, now: Long) {
        index = song
        plays.getOrPut(song) { DiscPlay(songs[song], now) }
    }

    private fun rest() {
        if (!waiting) plays[index]?.let(listener::onRested)
    }

    companion object {
        /** A longer gap than this between two ticks means that the phone slept. */
        const val ASLEEP_MS = 10_000L
        private const val MISTAKE_MS = 15_000L
        private const val EARLY_MS = 60_000L
    }
}
