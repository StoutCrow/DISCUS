/*
 * QueryDedupeTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test

class QueryDedupeTest {
    @Test
    fun `an answered query is not asked again, whatever its case or spacing`() {
        val dedupe = QueryDedupe()
        dedupe.isAnswered("ab") shouldBeEqualTo false
        dedupe.markAnswered("ab")
        dedupe.isAnswered(" AB ") shouldBeEqualTo true
        dedupe.isAnswered("abc") shouldBeEqualTo false
    }

    @Test
    fun `reset forgets the answer`() {
        val dedupe = QueryDedupe()
        dedupe.markAnswered("ab")
        dedupe.reset()
        dedupe.isAnswered("ab") shouldBeEqualTo false
    }
}
