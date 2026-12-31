/*
 * RoomClock.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

/**
 * How far the clock of the PC is ahead of the phone's, from questions and answers over the home
 * network. The answer that travelled shortest is the most exact. All in milliseconds.
 */
class RoomClock {
    private class Answer(val at: Double, val trip: Double, val ahead: Double)

    private val answers = ArrayDeque<Answer>()

    /** Null until there are enough answers to choose from. */
    val ahead: Double?
        get() = if (answers.size < ENOUGH) null else answers.minByOrNull { it.trip }?.ahead

    /** [asked] and [heard] by the phone's clock, [received] and [answered] by the PC's. */
    fun hear(asked: Double, received: Double, answered: Double, heard: Double) {
        val trip = (heard - asked) - (answered - received)
        if (!trip.isFinite() || trip < 0) return
        answers += Answer(heard, trip, ((received - asked) + (answered - heard)) / 2)
        while (answers.size > ENOUGH && answers.first().at < heard - KEPT_MS) {
            answers.removeFirst()
        }
    }

    fun forget() = answers.clear()

    private companion object {
        const val ENOUGH = 4
        const val KEPT_MS = 60_000
    }
}
