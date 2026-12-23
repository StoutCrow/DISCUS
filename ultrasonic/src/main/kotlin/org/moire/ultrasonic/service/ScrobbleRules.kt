/*
 * ScrobbleRules.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import kotlin.math.ceil
import org.moire.ultrasonic.data.isSdTrackId

/**
 * When a play counts as a scrobble: after half the song or four minutes, whichever comes
 * first, and never for tracks that only exist on this device (the server does not know them).
 */
object ScrobbleRules {
    const val MAX_THRESHOLD_MS = 4 * 60 * 1000L

    /** Played time after which the song is submitted; four minutes when the length is unknown. */
    fun thresholdMs(durationMs: Long?): Long = if (durationMs != null &&
        durationMs > 0
    ) {
        minOf(durationMs / 2, MAX_THRESHOLD_MS)
    } else {
        MAX_THRESHOLD_MS
    }

    fun shouldSubmit(playedMs: Long, durationMs: Long?): Boolean =
        playedMs >= thresholdMs(durationMs)

    fun isScrobblable(trackId: String): Boolean = trackId.isNotEmpty() && !isSdTrackId(trackId)
}

/**
 * Follows one song being played: counts only the time it was really playing (pauses and
 * seeks away do not count) and tells when it is due for submission. Pure, the caller passes
 * the clock in.
 */
class ScrobbleTracker {
    var trackId: String? = null
        private set
    var startedAtMs = 0L
        private set
    private var durationMs: Long? = null
    private var playedBeforeMs = 0L
    private var playingSinceMs: Long? = null
    private var submitted = false
    private var speed = 1f

    /** At twice the speed a song has played half after a quarter of its length. */
    @Synchronized
    fun setSpeed(value: Float, nowMs: Long) {
        playedBeforeMs = playedMs(nowMs)
        if (playingSinceMs != null) playingSinceMs = nowMs
        speed = value
    }

    @Synchronized
    fun start(id: String?, durationMs: Long?, nowMs: Long, playing: Boolean) {
        trackId = id
        this.durationMs = durationMs
        startedAtMs = nowMs
        playedBeforeMs = 0
        submitted = false
        playingSinceMs = if (playing) nowMs else null
    }

    @Synchronized
    fun setPlaying(playing: Boolean, nowMs: Long) {
        val since = playingSinceMs
        if (playing && since == null) {
            playingSinceMs = nowMs
        } else if (!playing && since != null) {
            playedBeforeMs = playedMs(nowMs)
            playingSinceMs = null
        }
    }

    @Synchronized
    fun playedMs(nowMs: Long): Long =
        playedBeforeMs + (playingSinceMs?.let { ((nowMs - it) * speed).toLong() } ?: 0L)

    /** True once, when the song has played long enough and was not submitted yet. */
    @Synchronized
    fun takeDue(nowMs: Long): Boolean {
        if (submitted || trackId == null) return false
        if (!ScrobbleRules.shouldSubmit(playedMs(nowMs), durationMs)) return false
        submitted = true
        return true
    }

    /** Milliseconds of playing left until the song is due, or null if paused or done. */
    @Synchronized
    fun msUntilDue(nowMs: Long): Long? {
        if (submitted || trackId == null || playingSinceMs == null) return null
        val left = (ScrobbleRules.thresholdMs(durationMs) - playedMs(nowMs)).coerceAtLeast(0)
        return ceil(left / speed).toLong()
    }
}

/** A submission that could not be sent yet. */
data class PendingScrobble(val serverId: Int, val trackId: String, val timeMs: Long)

/**
 * Submissions waiting for the server, kept in order and saved as text through [store] so
 * they survive a restart. Oldest entries are dropped past [MAX_ENTRIES].
 */
class ScrobbleQueue(private val store: Store) {
    interface Store {
        fun read(): String
        fun write(value: String)
    }

    @Synchronized
    fun add(entry: PendingScrobble) {
        if ('\t' in entry.trackId || '\n' in entry.trackId) return
        val all = (load() + entry).takeLast(MAX_ENTRIES)
        save(all)
    }

    @Synchronized
    fun size(): Int = load().size

    /** Everything waiting, oldest first (used to move the queue into the outbox). */
    @Synchronized
    fun entries(): List<PendingScrobble> = load()

    /** Forgets everything. Only call after the entries are safe somewhere else. */
    @Synchronized
    fun clear() = store.write("")

    /**
     * Sends the entries of [serverId] oldest first with [send]; an entry stays queued when
     * [send] fails, and sending stops at the first failure (the server is probably away).
     * Returns how many were sent.
     */
    @Synchronized
    @Suppress("TooGenericExceptionCaught")
    fun flush(serverId: Int, send: (PendingScrobble) -> Unit): Int {
        val remaining = ArrayList<PendingScrobble>()
        var sent = 0
        var failed = false
        for (entry in load()) {
            if (entry.serverId != serverId || failed) {
                remaining += entry
                continue
            }
            try {
                send(entry)
                sent++
            } catch (@Suppress("SwallowedException") e: Exception) {
                // Any failure means "try again later": the entry stays queued.
                failed = true
                remaining += entry
            }
        }
        if (sent > 0) save(remaining)
        return sent
    }

    private fun load(): List<PendingScrobble> = store.read().lineSequence().mapNotNull { line ->
        val parts = line.split('\t')
        if (parts.size != PARTS) return@mapNotNull null
        val server = parts[0].toIntOrNull() ?: return@mapNotNull null
        val time = parts[2].toLongOrNull() ?: return@mapNotNull null
        PendingScrobble(server, parts[1], time)
    }.toList()

    private fun save(entries: List<PendingScrobble>) {
        store.write(entries.joinToString("\n") { "${it.serverId}\t${it.trackId}\t${it.timeMs}" })
    }

    companion object {
        const val MAX_ENTRIES = 500
        private const val PARTS = 3
    }
}
