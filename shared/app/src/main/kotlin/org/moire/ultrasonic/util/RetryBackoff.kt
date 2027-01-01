/*
 * RetryBackoff.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/**
 * Decides whether a failed, cheap-to-retry job (a cover load) may be tried again. The wait doubles
 * with every failure up to [capMs], and after [maxRetries] retries it gives up for good, so a
 * missing cover never causes a request on every state change.
 */
class RetryBackoff(
    private val baseMs: Long = DEFAULT_BASE_MS,
    private val capMs: Long = DEFAULT_CAP_MS,
    private val maxRetries: Int = DEFAULT_MAX_RETRIES
) {
    /** [failures] so far (at least 1) and [sinceLastFailureMs] since the latest one. */
    fun mayRetry(failures: Int, sinceLastFailureMs: Long): Boolean {
        if (failures < 1 || failures > maxRetries) return false
        val wait = minOf(capMs, baseMs shl (failures - 1).coerceAtMost(MAX_SHIFT))
        return sinceLastFailureMs >= wait
    }

    private companion object {
        const val DEFAULT_BASE_MS = 2_000L
        const val DEFAULT_CAP_MS = 30_000L
        const val DEFAULT_MAX_RETRIES = 3
        const val MAX_SHIFT = 20
    }
}
