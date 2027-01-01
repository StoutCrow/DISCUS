/*
 * SleepTimer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/** What the sleep timer shows: nothing, a countdown, or "until the song ends". */
data class SleepState(val mode: SleepTimer.Mode = SleepTimer.Mode.OFF, val remainingMs: Long = 0)

/**
 * Stops playback after a set time (15, 30, 45 or 60 minutes) or at the end of the current
 * song, fading the volume out over the last [FADE_MS]. Pure logic: the player service owns
 * the one [shared] instance, feeds it the clock and the song's remaining time, and applies
 * the fade factor and the stop. The screen watches [state].
 */
class SleepTimer {
    enum class Mode { OFF, MINUTES, END_OF_TRACK }

    /** What to do at this moment: the volume factor and whether playback must stop now. */
    data class Tick(val fade: Float, val stopNow: Boolean)

    private var mode = Mode.OFF
    private var endAtMs = 0L
    private val _state = MutableStateFlow(SleepState())
    val state: StateFlow<SleepState> = _state

    val isActive: Boolean get() = mode != Mode.OFF

    /**
     * "End of track" is armed: the player must pause at the end of the current item. Waiting
     * for the transition to the next item stops too late, after the next song has started.
     */
    val stopsAtTrackEnd: Boolean get() = mode == Mode.END_OF_TRACK

    @Synchronized
    fun startMinutes(minutes: Int, nowMs: Long) {
        mode = Mode.MINUTES
        endAtMs = nowMs + minutes * MS_PER_MINUTE
        _state.value = SleepState(mode, minutes * MS_PER_MINUTE)
    }

    @Synchronized
    fun startEndOfTrack() {
        mode = Mode.END_OF_TRACK
        _state.value = SleepState(mode, 0)
    }

    @Synchronized
    fun cancel() {
        mode = Mode.OFF
        _state.value = SleepState()
    }

    /**
     * Advances the timer. [trackRemainingMs] is the time left in the current song (null if
     * unknown); it drives "end of track". When the timer is due it switches itself off.
     */
    @Synchronized
    fun tick(nowMs: Long, trackRemainingMs: Long?): Tick {
        val remaining = when (mode) {
            Mode.OFF -> return Tick(1f, false)
            Mode.MINUTES -> (endAtMs - nowMs).coerceAtLeast(0)
            Mode.END_OF_TRACK -> trackRemainingMs?.coerceAtLeast(0) ?: Long.MAX_VALUE
        }
        if (mode == Mode.MINUTES && remaining == 0L) {
            cancel()
            return Tick(0f, true)
        }
        val fade = if (remaining >= FADE_MS) 1f else remaining.toFloat() / FADE_MS
        // Publish only when the visible seconds change.
        if (mode == Mode.MINUTES &&
            _state.value.remainingMs / MS_PER_SECOND != remaining / MS_PER_SECOND
        ) {
            _state.value = SleepState(mode, remaining)
        }
        return Tick(fade, false)
    }

    /** The song reached its end: with "end of track" armed, playback stops. */
    @Synchronized
    fun onTrackEnded(): Boolean {
        if (mode != Mode.END_OF_TRACK) return false
        cancel()
        return true
    }

    companion object {
        const val FADE_MS = 10_000L
        val OPTIONS_MINUTES = listOf(15, 30, 45, 60)
        private const val MS_PER_MINUTE = 60_000L
        private const val MS_PER_SECOND = 1000L
        private const val SECONDS_PER_MINUTE = 60L

        /** The one timer of the app; the player service drives it. */
        val shared = SleepTimer()

        /** "12:05" style countdown. */
        fun format(remainingMs: Long): String {
            val totalSeconds = (remainingMs + MS_PER_SECOND - 1) / MS_PER_SECOND
            return "%d:%02d".format(
                totalSeconds / SECONDS_PER_MINUTE,
                totalSeconds % SECONDS_PER_MINUTE
            )
        }
    }
}
