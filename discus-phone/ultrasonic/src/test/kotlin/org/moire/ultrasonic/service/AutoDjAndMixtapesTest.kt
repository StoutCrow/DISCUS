/*
 * AutoDjAndMixtapesTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.util.concurrent.TimeUnit
import kotlin.random.Random
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.Settings
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class AutoDjAndMixtapesTest {
    @Before
    fun setUp() {
        bootstrapTestUApp()
    }

    @After
    fun tearDown() {
        UApp.instance = null
    }

    private fun track(
        id: String,
        title: String = "Song $id",
        artist: String = "Artist $id",
        genre: String? = "Indie Rock",
        duration: Int? = 200,
        starred: Boolean = false,
        userRating: Int? = null,
        isVideo: Boolean = false
    ) = Track(
        id = id,
        title = title,
        artist = artist,
        album = "Album $id",
        genre = genre,
        duration = duration,
        starred = starred,
        userRating = userRating,
        isVideo = isVideo
    )

    @Test
    fun `TapeBalancer splits ordered tracks evenly across Side A and Side B`() {
        val tracks = listOf(
            track("1", duration = 300),
            track("2", duration = 300),
            track("3", duration = 300),
            track("4", duration = 300)
        )
        val balanced = TapeBalancer.balance(tracks, minutes = 30, preserveOrder = true)
        assertTrue(balanced.fitsTape)
        assertEquals(900, balanced.sideCapacitySeconds)
        assertEquals(listOf("1", "2"), balanced.sideA.map { it.id })
        assertEquals(listOf("3", "4"), balanced.sideB.map { it.id })
        assertEquals(0, balanced.imbalanceSeconds)
    }

    @Test
    fun `TapeBalancer puts excess tracks into overflow`() {
        val tracks = listOf(
            track("1", duration = 700),
            track("2", duration = 700),
            track("3", duration = 700)
        )
        // 30-min tape -> 900s per side: 1 fits on A, 2 fits on B, 3 overflows.
        val balanced = TapeBalancer.balance(tracks, minutes = 30, preserveOrder = true)
        assertFalse(balanced.fitsTape)
        assertEquals(listOf("1"), balanced.sideA.map { it.id })
        assertEquals(listOf("2"), balanced.sideB.map { it.id })
        assertEquals(listOf("3"), balanced.overflow.map { it.id })
    }

    @Test
    fun `TapeBalancer greedy mode balances varied durations`() {
        val tracks = listOf(
            track("1", duration = 600),
            track("2", duration = 300),
            track("3", duration = 300)
        )
        val balanced = TapeBalancer.balance(tracks, minutes = 30, preserveOrder = false)
        assertTrue(balanced.fitsTape)
        assertEquals(600, balanced.sideASeconds)
        assertEquals(600, balanced.sideBSeconds)
        assertEquals(0, balanced.imbalanceSeconds)
    }

    @Test
    fun `PlayingTape part clamps out-of-bounds and negative positions`() {
        val tape = PlayingTape(
            name = "Test",
            minutes = 10,
            colour = null,
            songs = listOf("a", "b"),
            lengths = listOf(100), // intentionally shorter than songs
            onSideA = 1
        )
        assertEquals(0.0, tape.part(-1, 0L), 0.001)
        assertEquals(0.0, tape.part(5, 0L), 0.001)
        assertEquals(0.0, tape.part(0, -5_000L), 0.001)
        assertEquals(1.0, tape.part(1, 9_000_000L), 0.001)
    }

    @Test
    fun `TapeDeck rejects corrupt state and clears on empty put`() {
        Settings.preferences.edit().putString(
            "tape_playing",
            """{"songs":["a"],"lengths":[],"minutes":10,"onSideA":0,"name":"bad"}"""
        ).commit()
        assertNull(TapeDeck.inside(listOf("a")))

        val emptyTape = FoundList(
            list = MadeList(
                "t1",
                "Empty",
                1L,
                emptyList(),
                emptyList(),
                MadeList.Tape("", 60, null, null)
            ),
            sideA = emptyList(),
            sideB = emptyList(),
            missing = 0
        )
        TapeDeck.put(emptyTape)
        assertNull(TapeDeck.inside(listOf("a")))
    }

    @Test
    fun `PhoneMixtapes persists, lists, resolves, and deletes mixtapes`() {
        var backing = ""
        val store = PhoneMixtapes(
            readText = { backing },
            writeText = { backing = it },
            now = { 1_000L }
        )
        val t1 = track("1", title = "Alpha", duration = 240)
        val t2 = track("2", title = "Beta", duration = 240)
        val (created, overflow) = store.create(
            name = "Road Trip",
            note = "Late night",
            minutes = 60,
            colour = 0x112233,
            tracks = listOf(t1, t2),
            id = "mix-1"
        )
        assertTrue(overflow.isEmpty())
        assertEquals(1, store.list().size)
        assertNotNull(store.get("mix-1"))
        assertNotNull(store.get(created.listId))

        val resolved = store.resolve(created, listOf(t1, t2))
        assertEquals(listOf("1", "2"), resolved.songs.map { it.id })
        assertEquals(0, resolved.missing)

        assertTrue(store.delete("mix-1"))
        assertTrue(store.list().isEmpty())
    }

    @Test
    fun `PhoneMixtapes handles corrupt JSON gracefully`() {
        val store = PhoneMixtapes(readText = { "{not-valid-json" }, writeText = {})
        assertTrue(store.list().isEmpty())
    }

    @Test
    fun `AutoDj prioritizes matching genre, artist, energy, and tempo`() {
        val seed = track("seed", artist = "The Strokes", genre = "Indie Rock")
        val closeMatch =
            track("close", artist = "The Strokes", genre = "Indie Rock", starred = true)
        val genreMatch = track("genre", artist = "Interpol", genre = "Post Punk Indie")
        val offMatch = track("off", artist = "Mozart", genre = "Classical")

        val features = mapOf(
            "seed" to TrackFeatures(bpm = 120.0, energy = 0.8),
            "close" to TrackFeatures(bpm = 122.0, energy = 0.82),
            "genre" to TrackFeatures(bpm = 118.0, energy = 0.75),
            "off" to TrackFeatures(bpm = 70.0, energy = 0.15)
        )

        val result = AutoDj.generate(
            AutoDjRequest(
                seeds = listOf(seed),
                pool = listOf(offMatch, genreMatch, closeMatch),
                config = AutoDjConfig(size = 3),
                features = { features[it.id] },
                rng = Random(42)
            )
        )

        assertEquals(listOf("close", "genre", "off"), result.tracks.map { it.id })
        val closeReasons = result.reasons["close"].orEmpty()
        assertTrue(AutoDjReason.ARTIST in closeReasons)
        assertTrue(AutoDjReason.GENRE in closeReasons)
        assertTrue(AutoDjReason.ENERGY in closeReasons)
        assertTrue(AutoDjReason.TEMPO in closeReasons)
        assertTrue(AutoDjReason.LIKED in closeReasons)
    }

    @Test
    fun `AutoDj supports half-time and double-time tempo matching`() {
        val seed = track("seed", artist = "A", genre = "Electronic")
        val halfTime = track("half", artist = "B", genre = "Electronic")
        val mismatch = track("miss", artist = "C", genre = "Electronic")

        val features = mapOf(
            "seed" to TrackFeatures(bpm = 140.0, energy = 0.7),
            "half" to TrackFeatures(bpm = 70.0, energy = 0.7),
            "miss" to TrackFeatures(bpm = 100.0, energy = 0.7)
        )

        val harmonic = AutoDj.generate(
            AutoDjRequest(
                seeds = listOf(seed),
                pool = listOf(mismatch, halfTime),
                config = AutoDjConfig(size = 2, allowHalfDoubleBpm = true),
                features = { features[it.id] },
                rng = Random(1)
            )
        )
        assertEquals("half", harmonic.tracks.first().id)
        assertTrue(AutoDjReason.TEMPO in harmonic.reasons["half"].orEmpty())

        val strict = AutoDj.generate(
            AutoDjRequest(
                seeds = listOf(seed),
                pool = listOf(mismatch, halfTime),
                config = AutoDjConfig(size = 2, allowHalfDoubleBpm = false),
                features = { features[it.id] },
                rng = Random(1)
            )
        )
        assertFalse(AutoDjReason.TEMPO in strict.reasons["half"].orEmpty())
    }

    @Test
    fun `AutoDj avoids recentIds, excludedIds, and penalizes recentPlays`() {
        val now = 1_000_000_000L
        val seed = track("seed", artist = "Seed", genre = "Jazz")
        val recentIdTrack = track("recent-id", artist = "Seed", genre = "Jazz")
        val excludedTrack = track("excluded", artist = "Seed", genre = "Jazz")
        val playedJustNow = track("just-now", artist = "Seed", genre = "Jazz")
        val playedLongAgo = track("long-ago", artist = "Other", genre = "Jazz")

        val result = AutoDj.generate(
            AutoDjRequest(
                seeds = listOf(seed),
                pool = listOf(recentIdTrack, excludedTrack, playedJustNow, playedLongAgo),
                recentIds = setOf("recent-id"),
                excludedIds = setOf("excluded"),
                recentPlays = mapOf(
                    trackKey(playedJustNow) to now - TimeUnit.MINUTES.toMillis(5),
                    trackKey(playedLongAgo) to now - TimeUnit.DAYS.toMillis(5)
                ),
                nowMs = now,
                config = AutoDjConfig(size = 5),
                rng = Random(7)
            )
        )

        val ids = result.tracks.map { it.id }
        assertFalse("recent-id" in ids)
        assertFalse("excluded" in ids)
        assertEquals(listOf("long-ago", "just-now"), ids)
    }

    @Test
    fun `AutoDj caps and spaces out artists and skips videos`() {
        val seed = track("seed", artist = "Same", genre = "Pop")
        val pool = listOf(
            track("1", artist = "Same", genre = "Pop"),
            track("2", artist = "Same", genre = "Pop"),
            track("3", artist = "Same", genre = "Pop"),
            track("4", artist = "Other", genre = "Pop"),
            track("vid", artist = "Same", genre = "Pop", isVideo = true)
        )

        val result = AutoDj.generate(
            AutoDjRequest(
                seeds = listOf(seed),
                pool = pool,
                config = AutoDjConfig(size = 3, maxPerArtist = 2),
                rng = Random(3)
            )
        )

        assertEquals(3, result.tracks.size)
        assertFalse(result.tracks.any { it.isVideo })
        assertEquals(2, result.tracks.count { it.artist == "Same" })
        // "Other" should be placed between the two "Same" tracks.
        assertEquals(listOf("Same", "Other", "Same"), result.tracks.map { it.artist })
    }

    @Test
    fun `PhoneMixtapes fromTracks and toTracks round-trip playlist tracks`() {
        var backing = ""
        val store = PhoneMixtapes(
            readText = { backing },
            writeText = { backing = it },
            now = { 2_000L }
        )
        val t1 = track("1", title = "One", duration = 600)
        val t2 = track("2", title = "Two", duration = 600)
        val t3 = track("3", title = "Three", duration = 600)

        // 30-min tape -> 900s per side: t1 fits A, t2 fits B, t3 overflows.
        val (made, overflow) = store.fromTracks(
            name = "Weekend Mix",
            tracks = listOf(t1, t2, t3),
            minutes = 30
        )
        assertEquals("Weekend Mix", made.name)
        assertEquals(30, made.tape?.minutes)
        assertEquals(listOf("3"), overflow.map { it.id })

        val pool = listOf(t1, t2, t3)
        assertEquals(listOf("1", "2"), store.toTracks(made, pool).map { it.id })
        assertEquals(listOf("1", "2"), store.toTracks(made.id, pool).map { it.id })
        assertTrue(store.toTracks("missing-id", pool).isEmpty())
    }
}
