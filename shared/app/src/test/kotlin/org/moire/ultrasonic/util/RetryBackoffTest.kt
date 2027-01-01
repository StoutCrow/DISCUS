/*
 * RetryBackoffTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test

class RetryBackoffTest {
    private val backoff = RetryBackoff(baseMs = 1000, capMs = 3000, maxRetries = 3)

    @Test
    fun `no failure means no retry`() {
        backoff.mayRetry(0, 99_999) shouldBeEqualTo false
    }

    @Test
    fun `waits grow, are capped, and stop after the last retry`() {
        backoff.mayRetry(1, 999) shouldBeEqualTo false
        backoff.mayRetry(1, 1000) shouldBeEqualTo true
        backoff.mayRetry(2, 1999) shouldBeEqualTo false
        backoff.mayRetry(2, 2000) shouldBeEqualTo true
        backoff.mayRetry(3, 2999) shouldBeEqualTo false
        backoff.mayRetry(3, 3000) shouldBeEqualTo true
        backoff.mayRetry(4, 999_999) shouldBeEqualTo false
    }
}
