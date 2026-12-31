/*
 * SteadyTimeline.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.C
import androidx.media3.common.Player
import androidx.media3.common.Timeline
import androidx.media3.common.util.UnstableApi

/**
 * The player's queue, as one object for as long as it holds the same songs in the same order.
 *
 * ExoPlayer makes a new timeline whenever it learns a song's length, twice for every song that
 * starts. The session and each controller then compare it with the last one song by song, several
 * times over, on the main thread: with hundreds of songs the covers stutter. One object is equal
 * to itself at once, and always answers with the newest lengths.
 */
@androidx.annotation.OptIn(UnstableApi::class)
internal class SteadyTimeline private constructor(private var newest: Timeline) : Timeline() {

    override fun getWindowCount() = newest.windowCount

    override fun getWindow(index: Int, window: Window, defaultPositionProjectionUs: Long): Window =
        newest.getWindow(index, window, defaultPositionProjectionUs)

    override fun getPeriodCount() = newest.periodCount

    override fun getPeriod(index: Int, period: Period, setIds: Boolean): Period =
        newest.getPeriod(index, period, setIds)

    override fun getIndexOfPeriod(uid: Any) = newest.getIndexOfPeriod(uid)

    override fun getUidOfPeriod(index: Int): Any = newest.getUidOfPeriod(index)

    override fun getNextWindowIndex(index: Int, repeatMode: Int, shuffled: Boolean) =
        newest.getNextWindowIndex(index, repeatMode, shuffled)

    override fun getPreviousWindowIndex(index: Int, repeatMode: Int, shuffled: Boolean) =
        newest.getPreviousWindowIndex(index, repeatMode, shuffled)

    override fun getFirstWindowIndex(shuffled: Boolean) = newest.getFirstWindowIndex(shuffled)

    override fun getLastWindowIndex(shuffled: Boolean) = newest.getLastWindowIndex(shuffled)

    /** What stands for [timeline]: this object while the queue is the same, else a new one. */
    fun follow(timeline: Timeline): SteadyTimeline {
        if (timeline === newest) return this
        if (!holdsSameQueue(timeline)) return SteadyTimeline(timeline)
        newest = timeline
        return this
    }

    private fun holdsSameQueue(other: Timeline): Boolean {
        val songs = newest.windowCount
        if (other.windowCount != songs || other.periodCount != newest.periodCount) return false
        val mine = Window()
        val theirs = Window()
        return (0 until songs).all {
            val item = newest.getWindow(it, mine).mediaItem
            val otherItem = other.getWindow(it, theirs).mediaItem
            (item === otherItem || item == otherItem) && mine.uid == theirs.uid
        } && hasSameOrder(other)
    }

    private fun hasSameOrder(other: Timeline): Boolean {
        var index = newest.getFirstWindowIndex(true)
        if (index != other.getFirstWindowIndex(true)) return false
        while (index != C.INDEX_UNSET) {
            val next = newest.getNextWindowIndex(index, Player.REPEAT_MODE_OFF, true)
            if (next != other.getNextWindowIndex(index, Player.REPEAT_MODE_OFF, true)) return false
            index = next
        }
        return true
    }

    companion object {
        fun of(timeline: Timeline) = SteadyTimeline(timeline)
    }
}
