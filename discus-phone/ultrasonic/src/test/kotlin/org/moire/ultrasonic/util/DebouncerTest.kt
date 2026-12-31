/*
 * DebouncerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.delay
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runTest
import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class DebouncerTest {
    private val delayMs = 300L

    @Test
    fun `fast typing runs only the last request, after the pause`() = runTest {
        val ran = mutableListOf<String>()
        val debouncer = Debouncer(this, delayMs)

        listOf("a", "ab", "abc").forEach {
            debouncer.submit { ran.add(it) }
            advanceTimeBy(100)
        }
        ran shouldBeEqualTo emptyList()

        advanceTimeBy(delayMs)
        ran shouldBeEqualTo listOf("abc")
    }

    @Test
    fun `requests apart by more than the delay both run`() = runTest {
        val ran = mutableListOf<String>()
        val debouncer = Debouncer(this, delayMs)

        debouncer.submit { ran.add("first") }
        advanceTimeBy(delayMs + 1)
        debouncer.submit { ran.add("second") }
        advanceUntilIdle()

        ran shouldBeEqualTo listOf("first", "second")
    }

    @Test
    fun `a newer request cancels one that is already running`() = runTest {
        val finished = mutableListOf<String>()
        val debouncer = Debouncer(this, delayMs)

        debouncer.submit {
            delay(1000)
            finished.add("slow old search")
        }
        advanceTimeBy(delayMs + 10)
        debouncer.submit { finished.add("new search") }
        advanceUntilIdle()

        finished shouldBeEqualTo listOf("new search")
    }

    @Test
    fun `cancel drops the pending request`() = runTest {
        var ran = false
        val debouncer = Debouncer(this, delayMs)

        debouncer.submit { ran = true }
        debouncer.cancel()
        advanceUntilIdle()

        ran shouldBeEqualTo false
    }

    @Test
    fun `default delay is within the 250 to 300 ms range`() {
        (Debouncer.DEFAULT_DELAY_MS in 250L..300L) shouldBeEqualTo true
    }
}
