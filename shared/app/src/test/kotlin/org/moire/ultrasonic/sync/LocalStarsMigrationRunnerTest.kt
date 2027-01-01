package org.moire.ultrasonic.sync

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.sync.LocalStarsMigrationRunner.Outcome

class LocalStarsMigrationRunnerTest {
    private var done = false
    private var migrated = 0

    private fun runner(ids: Set<String>, catalog: Int) = LocalStarsMigrationRunner(
        legacyIds = { ids },
        catalogCount = { catalog },
        migrate = {
            migrated++
            ids.size
        },
        isDone = { done },
        markDone = { done = true }
    )

    @Test
    fun `runs once and not again`() {
        val r = runner(setOf("local-sd:V:1"), catalog = 10)
        r.run() shouldBeEqualTo Outcome.MIGRATED
        done.shouldBeTrue()
        r.run() shouldBeEqualTo Outcome.ALREADY_DONE
        migrated shouldBeEqualTo 1
    }

    @Test
    fun `waits while the card catalog is still empty`() {
        val r = runner(setOf("local-sd:V:1"), catalog = 0)
        r.run() shouldBeEqualTo Outcome.WAITING_FOR_CATALOG
        done.shouldBeFalse()
        migrated shouldBeEqualTo 0
    }

    @Test
    fun `nothing to move is marked done without touching the catalog`() {
        val r = runner(setOf("12345"), catalog = 0)
        r.run() shouldBeEqualTo Outcome.NOTHING_TO_MOVE
        done.shouldBeTrue()
        migrated shouldBeEqualTo 0
    }
}
