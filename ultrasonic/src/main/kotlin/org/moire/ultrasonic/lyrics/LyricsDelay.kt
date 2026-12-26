/*
 * LyricsDelay.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import android.content.Context
import android.os.SystemClock
import androidx.core.content.edit
import androidx.preference.PreferenceManager
import kotlin.math.abs
import org.moire.ultrasonic.R
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.audiofx.SoundOutput

/**
 * How much later the lyrics come than the player says, because a Bluetooth speaker sounds late.
 * Each speaker, cable and pair of headphones keeps its own, set by ear.
 */
object LyricsDelay {
    /** With the key of a [SoundOutput] behind it. */
    const val PREFIX = "lyrics_late_"
    const val MOST_MS = 2000
    const val STEP_MS = 50
    private const val CHECK_MS = 2000L
    private const val SECOND = 1000f

    private var checkedAt = -CHECK_MS
    private var known = 0

    private val prefs
        get() = PreferenceManager.getDefaultSharedPreferences(UApp.applicationContext())

    /** For where the music comes out now. That is asked at most every other second. */
    val nowMs: Int
        get() {
            val now = SystemClock.elapsedRealtime()
            if (now - checkedAt >= CHECK_MS) {
                known = of(SoundOutput.current(UApp.applicationContext()))
                checkedAt = now
            }
            return known
        }

    fun of(output: SoundOutput): Int =
        prefs.getInt(PREFIX + output.key, 0).coerceIn(-MOST_MS, MOST_MS)

    fun set(output: SoundOutput, ms: Int) {
        prefs.edit { putInt(PREFIX + output.key, ms.coerceIn(-MOST_MS, MOST_MS)) }
        checkedAt = -CHECK_MS
    }

    /** The place in the song that is heard while the player is at [positionMs]. */
    fun heard(positionMs: Long): Long = positionMs - nowMs

    fun text(context: Context, ms: Int): String {
        val seconds = "%.2f".format(abs(ms) / SECOND)
        return when {
            ms > 0 -> context.getString(R.string.lyrics_delay_later, seconds)
            ms < 0 -> context.getString(R.string.lyrics_delay_earlier, seconds)
            else -> context.getString(R.string.lyrics_delay_none)
        }
    }
}
