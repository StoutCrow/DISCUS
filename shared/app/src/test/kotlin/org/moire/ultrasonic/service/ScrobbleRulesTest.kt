/*
 * ScrobbleRulesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.Test

class ScrobbleRulesTest {
    @Test
    fun `half of a short song, four minutes of a long one`() {
        ScrobbleRules.thresholdMs(200_000) shouldBeEqualTo 100_000L
        ScrobbleRules.thresholdMs(1_200_000) shouldBeEqualTo 240_000L
        ScrobbleRules.thresholdMs(null) shouldBeEqualTo 240_000L
        ScrobbleRules.shouldSubmit(99_999, 200_000).shouldBeFalse()
        ScrobbleRules.shouldSubmit(100_000, 200_000).shouldBeTrue()
        ScrobbleRules.shouldSubmit(240_000, 3_600_000).shouldBeTrue()
    }

    @Test
    fun `local only tracks are never scrobbled`() {
        ScrobbleRules.isScrobblable("local-sd:EC95-4FBB:42").shouldBeFalse()
        ScrobbleRules.isScrobblable("").shouldBeFalse()
        ScrobbleRules.isScrobblable("1234").shouldBeTrue()
    }

    @Test
    fun `tracker counts only playing time`() {
        val tracker = ScrobbleTracker()
        tracker.start("a", 100_000, nowMs = 0, playing = true)
        tracker.msUntilDue(10_000) shouldBeEqualTo 40_000L
        tracker.setPlaying(false, 20_000)
        tracker.msUntilDue(500_000).shouldBeNull()
        tracker.takeDue(500_000).shouldBeFalse()
        tracker.setPlaying(true, 600_000)
        tracker.playedMs(610_000) shouldBeEqualTo 30_000L
        tracker.takeDue(630_000).shouldBeTrue()
        // Only once per play.
        tracker.takeDue(900_000).shouldBeFalse()
    }

    @Test
    fun `a new track resets the count`() {
        val tracker = ScrobbleTracker()
        tracker.start("a", 100_000, 0, true)
        tracker.takeDue(60_000).shouldBeTrue()
        tracker.start("b", 100_000, 60_000, true)
        tracker.takeDue(70_000).shouldBeFalse()
    }

    private class MemoryStore : ScrobbleQueue.Store {
        var text = ""
        override fun read() = text
        override fun write(value: String) {
            text = value
        }
    }

    @Test
    fun `queue keeps entries until they are sent, oldest first`() {
        val queue = ScrobbleQueue(MemoryStore())
        queue.add(PendingScrobble(1, "a", 10))
        queue.add(PendingScrobble(1, "b", 20))
        queue.add(PendingScrobble(2, "other-server", 30))
        val sent = ArrayList<String>()
        // The server fails on the second entry: it and later ones stay queued.
        queue.flush(1) {
            if (it.trackId ==
                "b"
            ) {
                error("offline")
            } else {
                sent += it.trackId
            }
        } shouldBeEqualTo
            1
        sent shouldBeEqualTo listOf("a")
        queue.size() shouldBeEqualTo 2
        queue.flush(1) { sent += it.trackId } shouldBeEqualTo 1
        sent shouldBeEqualTo listOf("a", "b")
        // The other server's entry is untouched.
        queue.size() shouldBeEqualTo 1
    }

    @Test
    fun `queue is capped and survives a restart`() {
        val store = MemoryStore()
        val queue = ScrobbleQueue(store)
        repeat(ScrobbleQueue.MAX_ENTRIES + 5) { queue.add(PendingScrobble(1, "t$it", it.toLong())) }
        ScrobbleQueue(store).size() shouldBeEqualTo ScrobbleQueue.MAX_ENTRIES
        val got = ArrayList<PendingScrobble>()
        ScrobbleQueue(store).flush(1) { got += it }
        got.first().trackId shouldBeEqualTo "t5"
    }
}
