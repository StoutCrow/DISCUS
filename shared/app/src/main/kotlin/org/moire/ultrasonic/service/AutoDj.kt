/*
 * AutoDj.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.util.concurrent.TimeUnit
import kotlin.math.abs
import kotlin.random.Random
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track

/** Optional audio characteristics for energy and tempo matching in [AutoDj]. */
data class TrackFeatures(val bpm: Double? = null, val energy: Double? = null)

/** Tuning parameters for [AutoDj.generate]. */
data class AutoDjConfig(
    val size: Int = DEFAULT_SIZE,
    val targetEnergy: Double? = null,
    val targetBpm: Double? = null,
    val energyTolerance: Double = DEFAULT_ENERGY_TOLERANCE,
    val bpmTolerance: Double = DEFAULT_BPM_TOLERANCE,
    val recentWindowMs: Long = TimeUnit.HOURS.toMillis(DEFAULT_RECENT_HOURS),
    val maxPerArtist: Int = DEFAULT_MAX_PER_ARTIST,
    val allowHalfDoubleBpm: Boolean = true
) {
    companion object {
        const val DEFAULT_SIZE = 30
        const val DEFAULT_ENERGY_TOLERANCE = 0.5
        const val DEFAULT_BPM_TOLERANCE = 30.0
        const val DEFAULT_RECENT_HOURS = 12L
        const val DEFAULT_MAX_PER_ARTIST = 3
    }
}

/** Why [AutoDj] picked a track. */
enum class AutoDjReason {
    GENRE,
    ARTIST,
    ENERGY,
    TEMPO,
    LIKED
}

/** Inputs for an on-device [AutoDj] queue generation pass. */
data class AutoDjRequest(
    val seeds: List<Track>,
    val pool: List<Track>,
    val recentIds: Set<String> = emptySet(),
    val recentPlays: Map<String, Long> = emptyMap(),
    val nowMs: Long = 0L,
    val excludedIds: Set<String> = emptySet(),
    val config: AutoDjConfig = AutoDjConfig(),
    val features: (Track) -> TrackFeatures? = { null },
    val rng: Random = Random.Default
)

/** Generated queue and per-track match reasons from [AutoDj.generate]. */
data class AutoDjResult(val tracks: List<Track>, val reasons: Map<String, List<AutoDjReason>>)

/**
 * Lightweight on-device Auto DJ queue generator.
 *
 * Scores candidate tracks by genre, artist, energy, and tempo similarity to the seed tracks
 * while avoiding recent repeats and spacing out artists.
 */
object AutoDj {
    private const val GENRE_WEIGHT = 2.0
    private const val ARTIST_WEIGHT = 1.1
    private const val ENERGY_WEIGHT = 1.4
    private const val TEMPO_WEIGHT = 1.2
    private const val STARRED_WEIGHT = 0.4
    private const val LIKED_WEIGHT = 0.25
    private const val JITTER_WEIGHT = 0.15
    private const val RECENCY_PENALTY = 2.5
    private const val LIKED_RATING = 4
    private const val MIN_GENRE_MATCH = 0.25
    private const val MIN_FEATURE_MATCH = 0.4
    private const val TRANSITION_STEP_PENALTY = 0.5
    private const val BPM_SCALE = 2.0

    private data class Candidate(
        val track: Track,
        val artistKey: String,
        val features: TrackFeatures?,
        val score: Double,
        val reasons: List<AutoDjReason>
    )

    fun generate(request: AutoDjRequest): AutoDjResult {
        val targetSize = request.config.size
        if (targetSize <= 0 || request.pool.isEmpty()) {
            return AutoDjResult(emptyList(), emptyMap())
        }

        val seedIds = request.seeds.mapTo(HashSet()) { it.id }
        val seedKeys = request.seeds.mapTo(HashSet(), SongMix::keyOf)
        val blockedIds = request.excludedIds + request.recentIds + seedIds
        val blockedKeys = HashSet<String>(seedKeys)

        val candidatesPool = request.pool
            .asSequence()
            .filter { !it.isVideo }
            .filter { it.id !in blockedIds }
            .distinctBy(SongMix::keyOf)
            .filter { SongMix.keyOf(it) !in blockedKeys }
            .toList()

        if (candidatesPool.isEmpty()) {
            return AutoDjResult(emptyList(), emptyMap())
        }

        val seedArtists = request.seeds.mapNotNullTo(HashSet()) {
            sortKey(it.artist).ifEmpty { null }
        }
        val seedGenres = request.seeds.map {
            SongMix.genreWords(it.genre)
        }.filter { it.isNotEmpty() }
        val seedFeatures = request.seeds.mapNotNull(request.features)
        val targetEnergy = request.config.targetEnergy
            ?: seedFeatures.mapNotNull { it.energy }.takeIf { it.isNotEmpty() }?.average()
        val targetBpm = request.config.targetBpm
            ?: seedFeatures.mapNotNull { it.bpm?.takeIf { b -> b > 0.0 } }
                .takeIf { it.isNotEmpty() }?.average()

        val scored = candidatesPool.map { track ->
            scoreCandidate(
                track = track,
                request = request,
                seedArtists = seedArtists,
                seedGenres = seedGenres,
                targetEnergy = targetEnergy,
                targetBpm = targetBpm
            )
        }.sortedByDescending { it.score }

        val picked = selectWithArtistCap(scored, targetSize, request.config.maxPerArtist)
        val ordered = flowOrder(picked, request.config.allowHalfDoubleBpm)
        val reasons = ordered.associate { it.track.id to it.reasons }
        return AutoDjResult(ordered.map { it.track }, reasons)
    }

    private fun scoreCandidate(
        track: Track,
        request: AutoDjRequest,
        seedArtists: Set<String>,
        seedGenres: List<Set<String>>,
        targetEnergy: Double?,
        targetBpm: Double?
    ): Candidate {
        val artistKey = sortKey(track.artist)
        val feat = request.features(track)
        val reasons = ArrayList<AutoDjReason>()
        var score = 0.0

        val genreSim = maxGenreSimilarity(SongMix.genreWords(track.genre), seedGenres)
        if (genreSim > 0.0) {
            score += GENRE_WEIGHT * genreSim
            if (genreSim >= MIN_GENRE_MATCH) reasons += AutoDjReason.GENRE
        }

        if (artistKey.isNotEmpty() && artistKey in seedArtists) {
            score += ARTIST_WEIGHT
            reasons += AutoDjReason.ARTIST
        }

        val energySim = energySimilarity(feat?.energy, targetEnergy, request.config.energyTolerance)
        if (energySim != null) {
            score += ENERGY_WEIGHT * energySim
            if (energySim >= MIN_FEATURE_MATCH) reasons += AutoDjReason.ENERGY
        }

        val tempoSim = tempoSimilarity(
            feat?.bpm,
            targetBpm,
            request.config.bpmTolerance,
            request.config.allowHalfDoubleBpm
        )
        if (tempoSim != null) {
            score += TEMPO_WEIGHT * tempoSim
            if (tempoSim >= MIN_FEATURE_MATCH) reasons += AutoDjReason.TEMPO
        }

        if (track.starred) {
            score += STARRED_WEIGHT
            reasons += AutoDjReason.LIKED
        } else if ((track.userRating ?: 0) >= LIKED_RATING) {
            score += LIKED_WEIGHT
            reasons += AutoDjReason.LIKED
        }

        score -= recencyPenalty(track, request)
        score += request.rng.nextDouble() * JITTER_WEIGHT

        return Candidate(track, artistKey, feat, score, reasons)
    }

    private fun maxGenreSimilarity(candidate: Set<String>, seeds: List<Set<String>>): Double {
        if (candidate.isEmpty() || seeds.isEmpty()) return 0.0
        return seeds.maxOf { seed ->
            val shared = candidate.count { it in seed }
            if (shared == 0) 0.0 else shared.toDouble() / (candidate.size + seed.size - shared)
        }
    }

    private fun energySimilarity(candidate: Double?, target: Double?, tolerance: Double): Double? {
        if (candidate == null || target == null || tolerance <= 0.0) return null
        val diff = abs(candidate - target)
        return (1.0 - (diff / tolerance)).coerceIn(0.0, 1.0)
    }

    private fun tempoSimilarity(
        candidateBpm: Double?,
        targetBpm: Double?,
        tolerance: Double,
        allowHalfDouble: Boolean
    ): Double? {
        if (candidateBpm == null || targetBpm == null) return null
        if (candidateBpm <= 0.0 || targetBpm <= 0.0 || tolerance <= 0.0) return null
        val diff = minBpmDiff(candidateBpm, targetBpm, allowHalfDouble)
        return (1.0 - (diff / tolerance)).coerceIn(0.0, 1.0)
    }

    private fun minBpmDiff(a: Double, b: Double, allowHalfDouble: Boolean): Double {
        val direct = abs(a - b)
        if (!allowHalfDouble) return direct
        return minOf(direct, abs(a * BPM_SCALE - b), abs(a / BPM_SCALE - b))
    }

    private fun recencyPenalty(track: Track, request: AutoDjRequest): Double {
        val window = request.config.recentWindowMs
        if (window <= 0L || request.nowMs <= 0L) return 0.0
        val lastPlayedAt =
            request.recentPlays[trackKey(track)] ?: track.lastPlayed?.time ?: return 0.0
        val ago = request.nowMs - lastPlayedAt
        if (ago < 0L || ago >= window) return 0.0
        return RECENCY_PENALTY * (1.0 - ago.toDouble() / window.toDouble())
    }

    private fun selectWithArtistCap(
        sorted: List<Candidate>,
        targetSize: Int,
        maxPerArtist: Int
    ): List<Candidate> {
        val cap = maxPerArtist.coerceAtLeast(1)
        val picked = ArrayList<Candidate>(minOf(targetSize, sorted.size))
        val skipped = ArrayList<Candidate>()
        val counts = HashMap<String, Int>()

        for (candidate in sorted) {
            if (picked.size >= targetSize) break
            val count = counts[candidate.artistKey] ?: 0
            if (candidate.artistKey.isNotEmpty() && count >= cap) {
                skipped += candidate
                continue
            }
            counts[candidate.artistKey] = count + 1
            picked += candidate
        }

        for (candidate in skipped) {
            if (picked.size >= targetSize) break
            picked += candidate
        }
        return picked
    }

    private fun flowOrder(picked: List<Candidate>, allowHalfDoubleBpm: Boolean): List<Candidate> {
        if (picked.size <= 2) return picked
        val remaining = picked.toMutableList()
        val ordered = ArrayList<Candidate>(picked.size)
        ordered += remaining.removeAt(0)

        while (remaining.isNotEmpty()) {
            val prev = ordered.last()
            val nonRepeat = remaining.filter {
                it.artistKey.isEmpty() || it.artistKey != prev.artistKey
            }
            val pool = nonRepeat.ifEmpty { remaining }
            val next = pool.maxByOrNull { candidate ->
                candidate.score -
                    transitionCost(prev.features, candidate.features, allowHalfDoubleBpm)
            } ?: remaining.first()
            remaining.remove(next)
            ordered += next
        }
        return ordered
    }

    private fun transitionCost(
        a: TrackFeatures?,
        b: TrackFeatures?,
        allowHalfDoubleBpm: Boolean
    ): Double {
        if (a == null || b == null) return 0.0
        var cost = 0.0
        if (a.energy != null && b.energy != null) {
            cost += abs(a.energy - b.energy) * TRANSITION_STEP_PENALTY
        }
        if (a.bpm != null && b.bpm != null && a.bpm > 0.0 && b.bpm > 0.0) {
            val bpmGap =
                minBpmDiff(a.bpm, b.bpm, allowHalfDoubleBpm) / AutoDjConfig.DEFAULT_BPM_TOLERANCE
            cost += bpmGap.coerceAtMost(1.0) * TRANSITION_STEP_PENALTY
        }
        return cost
    }
}
