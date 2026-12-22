/*
 * RequestLimiter.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

/**
 * Lets at most one request through per [minIntervalMs]. MusicBrainz asks for one per second.
 * [acquire] blocks the calling thread, so call it off the main thread.
 */
class RequestLimiter(
    private val minIntervalMs: Long = 1000,
    private val nowMs: () -> Long = { System.nanoTime() / NANOS_PER_MS },
    private val sleepMs: (Long) -> Unit = { Thread.sleep(it) }
) {
    private var lastMs: Long? = null

    @Synchronized
    fun acquire() {
        val last = lastMs
        if (last != null) {
            val wait = last + minIntervalMs - nowMs()
            if (wait > 0) sleepMs(wait)
        }
        lastMs = nowMs()
    }

    private companion object {
        const val NANOS_PER_MS = 1_000_000L
    }
}
