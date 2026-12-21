/*
 * RadioBuilderTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import kotlin.random.Random
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.domain.Track

class RadioBuilderTest {
    private fun t(id: String, title: String = "t$id", artist: String = "a$id") =
        Track(id = id, title = title, artist = artist, album = "al")

    private val rng = Random(1)

    @Test
    fun `seed leads, then similar, no duplicates`() {
        val seed = t("1")
        val result = RadioBuilder.build(
            seed,
            similar = listOf(t("2"), t("1"), t("3")),
            top = listOf(t("3")),
            local = emptyList(),
            random = emptyList(),
            rng = rng
        )
        result.map { it.id } shouldBeEqualTo listOf("1", "2", "3")
    }

    @Test
    fun `local songs are mixed in and random songs fill up to the size`() {
        val similar = (1..9).map { t("s$it") }
        val local = (1..3).map { t("local-sd:V:$it") }
        val random = (1..100).map { t("r$it") }
        val result = RadioBuilder.build(
            t("seed"),
            similar,
            emptyList(),
            local,
            random,
            size = 20,
            rng = rng
        )
        result.size shouldBeEqualTo 20
        result.first().id shouldBeEqualTo "seed"
        (result.count { it.id.startsWith("local-sd") } == 3).shouldBeTrue()
        // A local song sits among the first songs, not only at the end.
        (result.take(8).any { it.id.startsWith("local-sd") }).shouldBeTrue()
        result.map { it.id }.distinct().size shouldBeEqualTo 20
    }

    @Test
    fun `without a server the local songs alone make a radio`() {
        val local = (1..5).map { t("local-sd:V:$it") }
        RadioBuilder.build(
            null,
            emptyList(),
            emptyList(),
            local,
            emptyList(),
            rng = rng
        ).size shouldBeEqualTo
            5
    }
}
