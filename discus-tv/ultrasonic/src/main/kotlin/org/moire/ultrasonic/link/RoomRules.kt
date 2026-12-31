/*
 * RoomRules.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import kotlin.math.abs

/** True while this device plays along with a PC: then nothing is counted, saved or faded. */
object RoomMode {
    @Volatile
    var on = false
}

/**
 * The PC's clock as seen from here. The answer with the shortest way there and back of the last
 * minute is the best one: on Wi-Fi most of the error is one slow direction. Pure.
 */
class RoomClock {
    private class Sample(val at: Double, val trip: Double, val ahead: Double)

    private val samples = ArrayDeque<Sample>()

    /** [t0] and [t3] on this clock, [t1] and [t2] on the PC's; all in milliseconds. */
    fun add(t0: Double, t1: Double, t2: Double, t3: Double) {
        samples.addLast(Sample(t3, (t3 - t0) - (t2 - t1), ((t1 - t0) + (t2 - t3)) / 2))
        while (samples.first().at < t3 - KEPT_MS) samples.removeFirst()
    }

    /** PC time = own time + this. Null until the first answer. */
    val ahead: Double? get() = samples.minByOrNull { it.trip }?.ahead

    fun clear() = samples.clear()

    private companion object {
        const val KEPT_MS = 60_000.0
    }
}

/** What to do about being [offMs] ahead of where the sound should be. Pure. */
object RoomRules {
    const val CLOSE_MS = 15
    const val FAR_MS = 100
    const val FASTER = 1.015f
    const val SLOWER = 0.985f

    sealed interface Step {
        data class Speed(val speed: Float) : Step
        data object Seek : Step
    }

    fun step(offMs: Long): Step = when {
        abs(offMs) > FAR_MS -> Step.Seek
        abs(offMs) < CLOSE_MS -> Step.Speed(1f)
        offMs > 0 -> Step.Speed(SLOWER)
        else -> Step.Speed(FASTER)
    }
}
