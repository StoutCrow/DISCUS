/*
 * Debouncer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * Runs only the latest request, and only after [delayMs] without a newer one: typing "abc" fast
 * costs one search, not three. A request that is already running when a newer one arrives is
 * cancelled too, so a slow old answer can never replace a newer one.
 */
class Debouncer(private val scope: CoroutineScope, private val delayMs: Long = DEFAULT_DELAY_MS) {
    private var job: Job? = null

    fun submit(action: suspend () -> Unit) {
        job?.cancel()
        job = scope.launch {
            delay(delayMs)
            action()
        }
    }

    fun cancel() {
        job?.cancel()
        job = null
    }

    companion object {
        const val DEFAULT_DELAY_MS = 300L
    }
}
