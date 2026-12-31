/*
 * RoomPace.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import kotlin.math.abs
import kotlin.math.sign
import org.moire.ultrasonic.domain.Track

/** The player of a room. For the main thread. */
interface RoomSound {
    /** [ready] when it plays or can do so at once. */
    data class Place(
        val id: String?,
        val positionMs: Long,
        val ready: Boolean,
        val failed: Boolean = false
    )

    fun place(): Place

    /** Gets [song] ready at [positionMs], without playing it, with [next] to follow. */
    fun cue(song: Track, next: Track?, positionMs: Long)

    /** What follows the current song. */
    fun follow(next: Track?)
    fun play()
    fun pause()
    fun speed(speed: Float)
    fun mute(on: Boolean)
    fun close()
}

/**
 * Gets the sound to where the PC's is and keeps it there: it starts silent at a moment set in
 * advance, is heard once it is right, and is then only made a little faster or slower.
 */
class RoomPace(private val sound: RoomSound) {
    private var cue: Double? = null
    private var lead = LEAD_MS

    /** How long this phone takes from being told to play until it is heard. */
    private var startLag = 0.0
    private var movedAt = Double.NEGATIVE_INFINITY
    private var isFresh = false
    private var speed = 1f

    /** Where it is minus where it should be, once that is known. */
    var off: Double? = null
        private set
    var muted = true
        private set

    /** Whether the next look has to come soon. */
    val hurried get() = cue != null || muted

    fun stop() {
        cue = null
        off = null
        setSpeed(1f)
        mute(true)
        sound.pause()
    }

    /** At [now], when [song] should be at [should]. */
    fun step(song: Track, next: Track?, should: Double, now: Double) {
        val place = sound.place()
        val at = cue
        when {
            place.id != song.id -> if (should >= 0 || muted) move(song, next, should, now)
            at != null -> if (place.ready) start(song, next, at - should, now)
            place.ready && now - movedAt >= SETTLE_MS -> follow(song, next, should, now)
        }
    }

    private fun move(song: Track, next: Track?, should: Double, now: Double) {
        mute(true)
        setSpeed(1f)
        off = null
        val target = (should + lead).coerceAtLeast(0.0)
        cue = target
        movedAt = now
        sound.cue(song, next, target.toLong())
    }

    private fun start(song: Track, next: Track?, left: Double, now: Double) {
        if (left > startLag) return
        if (left < startLag - LATE_MS) {
            // It took too long to open: further ahead this time.
            lead = (lead * 2).coerceAtMost(MAX_LEAD_MS)
            return move(song, next, (cue ?: 0.0) - left, now)
        }
        cue = null
        lead = LEAD_MS
        isFresh = true
        movedAt = now
        sound.play()
    }

    private fun follow(song: Track, next: Track?, should: Double, now: Double) {
        val by = sound.place().positionMs - should
        off = by
        if (isFresh) {
            isFresh = false
            startLag = (startLag - by).coerceIn(0.0, MAX_LAG_MS)
        }
        if (abs(by) > FAR_MS) {
            mute(true)
            if (now - movedAt >= AGAIN_MS) move(song, next, should, now)
            return
        }
        setSpeed(speedFor(by))
        if (abs(by) < HEARD_MS) mute(false)
    }

    private fun speedFor(by: Double): Float {
        val isTurning = speed != 1f
        val isRight = abs(by) < if (isTurning) RIGHT_MS else NEAR_MS
        // Past the mark.
        val isOver = isTurning && sign(by) == sign(speed - 1.0)
        return when {
            isRight || (isOver && abs(by) < NEAR_MS) -> 1f
            abs(by) <= HEARD_MS -> 1f - sign(by).toFloat() * SLIGHT
            else -> 1f - sign(by).toFloat() * if (muted) UNHEARD else FAST
        }
    }

    private fun setSpeed(to: Float) {
        if (to == speed) return
        speed = to
        sound.speed(to)
    }

    private fun mute(on: Boolean) {
        if (on == muted) return
        muted = on
        sound.mute(on)
    }

    private companion object {
        const val LEAD_MS = 700.0
        const val MAX_LEAD_MS = 8_000.0
        const val LATE_MS = 60.0
        const val MAX_LAG_MS = 500.0
        const val SETTLE_MS = 500.0
        const val AGAIN_MS = 2_000.0
        const val FAR_MS = 100.0
        const val HEARD_MS = 40.0
        const val NEAR_MS = 15.0
        const val RIGHT_MS = 4.0
        const val SLIGHT = 0.01f
        const val FAST = 0.02f

        /** Nobody hears it catch up. */
        const val UNHEARD = 0.06f
    }
}
