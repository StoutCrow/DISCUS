/*
 * CrossfadePlanner.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import org.moire.ultrasonic.domain.Track

/**
 * Plans the fade between two songs. A fade of N seconds lowers the end of a song over the
 * last N/2 seconds and raises the start of the next one over its first N/2 seconds, so
 * the songs never overlap (one player, still gapless). Nothing happens between songs of the
 * same album, so an album plays through unchanged.
 */
object CrossfadePlanner {
    const val MAX_SECONDS = 12

    /** Half of the fade: the length of the fade-out, and of the fade-in. */
    fun fadeHalfMs(seconds: Int): Long = seconds.coerceIn(0, MAX_SECONDS) * 1000L / 2

    /** True when a fade belongs between [from] and [to]. */
    fun shouldFade(from: Track?, to: Track?): Boolean {
        if (from == null || to == null) return false
        return !sameAlbum(from, to)
    }

    fun sameAlbum(a: Track, b: Track): Boolean {
        val idA = a.albumId
        val idB = b.albumId
        if (!idA.isNullOrEmpty() && !idB.isNullOrEmpty()) return idA == idB
        val albumA = a.album?.trim()?.lowercase()
        val albumB = b.album?.trim()?.lowercase()
        if (albumA.isNullOrEmpty() || albumB.isNullOrEmpty()) return false
        return albumA == albumB &&
            a.artist?.trim()?.lowercase() == b.artist?.trim()?.lowercase()
    }

    /**
     * Volume factor (0..1) at [positionMs] of a song that lasts [durationMs].
     * [fadeOut]: a different album follows; [fadeIn]: the song came after a different album.
     */
    fun factor(
        positionMs: Long,
        durationMs: Long?,
        seconds: Int,
        fadeIn: Boolean,
        fadeOut: Boolean
    ): Float {
        val half = fadeHalfMs(seconds)
        if (half <= 0) return 1f
        var factor = 1f
        if (fadeIn &&
            positionMs < half
        ) {
            factor = minOf(factor, positionMs.coerceAtLeast(0).toFloat() / half)
        }
        if (fadeOut && durationMs != null && durationMs > 0) {
            val left = durationMs - positionMs
            if (left < half) factor = minOf(factor, left.coerceAtLeast(0).toFloat() / half)
        }
        return factor
    }
}
