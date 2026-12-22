/*
 * PhoneCopies.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.data

import java.io.File
import kotlin.math.abs
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.BooleanSetting
import org.moire.ultrasonic.util.Settings

/** Settings > Play the phone's file first. */
object PhoneFirst {
    var on by BooleanSetting("phone_first", true)
}

/**
 * Finds the file on the phone that holds the same song as a server track. The song stays the
 * server's (stars, play counts and the queue use its id); only the sound comes from the phone.
 */
class PhoneCopies(
    private val dao: SdCardLibraryDao,
    private val enabled: () -> Boolean = { PhoneFirst.on && Settings.scanSdCardEnabled }
) {
    /** The path of the phone's copy, or null when there is none or the setting is off. */
    fun find(track: Track): String? = find(keyOf(track))

    /** [key] is made by [keyOf]. Reads the database: call it off the main thread. */
    fun find(key: String): String? {
        val parts = key.split('\n')
        if (parts.size != KEY_PARTS || !enabled()) return null
        val duration = parts[0].toIntOrNull()
        val (artist, album, title) = parts.drop(1)
        if (duration == null || title.isEmpty()) return null
        return sdOrServer(null) {
            dao.tracksByAlbumName(album).firstOrNull {
                it.titleSort == title && it.artistSort == artist &&
                    it.duration.isNear(duration) && File(it.path).canRead()
            }?.path
        }
    }

    // A live or extended version often has the same name; its length tells it apart.
    private fun Int?.isNear(other: Int) = this != null && abs(this - other) <= MAX_DIFFERENCE_S

    companion object {
        private const val KEY_PARTS = 4
        private const val MAX_DIFFERENCE_S = 3

        /** What a track is matched by, as one text that fits in a playback address. */
        fun keyOf(track: Track): String = (
            listOf("${track.duration}") + listOf(track.artist, track.album, track.title)
                .map { sortKey(it).replace('\n', ' ') }
            ).joinToString("\n")
    }
}
