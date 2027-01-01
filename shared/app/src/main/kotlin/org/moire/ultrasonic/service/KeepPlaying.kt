/*
 * KeepPlaying.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.BooleanSetting

/** Settings > Keep playing: similar songs follow when the queue runs out. */
object KeepPlaying {
    var on by BooleanSetting("keep_playing", true)

    private const val ADDED = 25

    /** An episode or a video is not the start of more music. */
    fun continues(track: Track) = !track.isVideo && track.type != "podcast"

    /** The songs of a [radio] that are not in the queue yet, on the server or on the phone. */
    fun next(radio: List<Track>, queued: Set<String>): List<Track> =
        radio.filter { trackKey(it) !in queued }.take(ADDED)
}
