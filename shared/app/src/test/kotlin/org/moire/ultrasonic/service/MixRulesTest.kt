package org.moire.ultrasonic.service

import java.util.Date
import java.util.concurrent.TimeUnit
import kotlin.random.Random
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.moire.ultrasonic.data.overlay.PlayCount
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track

class MixRulesTest {
    private val now = TimeUnit.DAYS.toMillis(1_000)
    private val songs = listOf(
        song("starred", starred = true),
        song("four", rating = 4, plays = 1, lastDaysAgo = 90),
        song("three", rating = 3, plays = 1, lastDaysAgo = 90),
        song("often", plays = 5, lastDaysAgo = 90),
        song("yesterday", rating = 5, plays = 5, lastDaysAgo = 1),
        song("new")
    )

    private fun pick(
        mix: Mix,
        ever: Map<String, PlayCount> = emptyMap(),
        lately: Map<String, PlayCount> = emptyMap()
    ) = MixRules(now, ever, lately).pick(mix, songs, Random(1)).map { it.id }

    @Test
    fun `favourites are starred or rated four and more`() {
        assertEquals(setOf("starred", "four", "yesterday"), pick(Mix.FAVOURITES).toSet())
    }

    @Test
    fun `rediscover brings back what was liked or played often, long ago`() {
        assertEquals(setOf("four", "often"), pick(Mix.REDISCOVER).toSet())
    }

    @Test
    fun `a play on this phone counts though the server was not told`() {
        val key = trackKey(songs.first { it.id == "often" })
        val here = mapOf(key to PlayCount(key, 1, now - 1))
        assertEquals(listOf("four"), pick(Mix.REDISCOVER, ever = here))
    }

    @Test
    fun `not played yet leaves out what the server or this phone played`() {
        val key = trackKey(songs.last())
        assertEquals(setOf("starred", "new"), pick(Mix.NEVER_PLAYED).toSet())
        val here = mapOf(key to PlayCount(key, 1, now))
        assertEquals(listOf("starred"), pick(Mix.NEVER_PLAYED, ever = here))
    }

    @Test
    fun `worth keeping are the played lately, then the liked, then the often played`() {
        val key = trackKey(songs.last())
        val rules = MixRules(now, emptyMap(), mapOf(key to PlayCount(key, 2, now)))
        val ids = rules.worthKeeping(songs) { it.id == "four" }.map { it.id }
        assertEquals(listOf("new", "four", "yesterday", "starred", "often"), ids)
    }

    @Test
    fun `on repeat has the songs of this month, the most played first`() {
        fun plays(id: String, count: Int) = trackKey(songs.first { it.id == id })
            .let { it to PlayCount(it, count, now) }
        val lately = mapOf(plays("new", 2), plays("four", 6), plays("often", 1))
        assertEquals(listOf("four", "new"), pick(Mix.ON_REPEAT, lately = lately))
    }

    @Test
    fun `a mix is the same for the same day and never longer than its size`() {
        val many = (0 until 200).map { song("s$it", starred = true) }
        val rules = MixRules(now, emptyMap(), emptyMap())
        val today = rules.pick(Mix.FAVOURITES, many, Random(5))
        assertEquals(MixRules.SIZE, today.size)
        assertEquals(today, rules.pick(Mix.FAVOURITES, many, Random(5)))
        assertNotEquals(today, rules.pick(Mix.FAVOURITES, many, Random(6)))
    }

    @Test
    fun `keep playing adds only songs that are not in the queue`() {
        val added = KeepPlaying.next(songs, songs.take(2).map(::trackKey).toSet())
        assertEquals(listOf("three", "often", "yesterday", "new"), added.map { it.id })
        assertTrue(KeepPlaying.next((0 until 90).map { song("s$it") }, emptySet()).size < 90)
    }

    private fun song(
        id: String,
        starred: Boolean = false,
        rating: Int? = null,
        plays: Int? = null,
        lastDaysAgo: Long? = null
    ) = Track(
        id = id,
        title = id,
        artist = "Band",
        starred = starred,
        userRating = rating,
        playCount = plays,
        lastPlayed = lastDaysAgo?.let { Date(now - TimeUnit.DAYS.toMillis(it)) }
    )
}
