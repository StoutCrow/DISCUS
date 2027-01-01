/*
 * SongMix.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.content.res.Resources
import androidx.annotation.StringRes
import java.util.concurrent.TimeUnit
import kotlin.math.abs
import kotlin.random.Random
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track

/** What a mix is made from. A sign that is missing is left out, not held against a song. */
class MixWish(
    val seeds: List<Track>,
    val disliked: List<Track> = emptyList(),
    /** Songs not to pick, by [SongMix.keyOf]. */
    val exclude: Set<String> = emptySet(),
    /** What the server calls similar, by [SongMix.keyOf]. */
    val similar: Set<String> = emptySet(),
    val heard: MixHistory = MixHistory(emptyList(), 0),
    val count: Int = SongMix.SIZE,
    /** The songs with a like, by [SongMix.keyOf]. */
    val liked: Set<String> = emptySet()
)

/** What the listening history says about songs. */
class MixHistory(private val plays: List<PlayRow>, private val now: Long) {
    private val last = HashMap<String, Long>().also { map ->
        plays.forEach { map[it.trackKey] = maxOf(it.startedAt, map[it.trackKey] ?: 0) }
    }

    /** Less for a song that was only just on. */
    fun tired(track: Track): Double {
        val ago = now - (last[trackKey(track)] ?: return 0.0)
        return when {
            ago < TimeUnit.HOURS.toMillis(TODAY_HOURS) -> TODAY
            ago < TimeUnit.DAYS.toMillis(WEEK_DAYS) -> THIS_WEEK
            else -> 0.0
        }
    }

    /** From 0 to 1: how often a song played in one sitting with the [seeds]. */
    fun together(seeds: List<Track>): Map<String, Double> {
        val wanted = seeds.mapTo(HashSet(), ::trackKey)
        val counts = HashMap<String, Int>()
        sittings().filter { sitting -> sitting.any { it in wanted } }
            .forEach { sitting -> sitting.forEach { counts.merge(it, 1, Int::plus) } }
        return counts.mapValues { (_, times) -> (times / OFTEN).coerceAtMost(1.0) }
    }

    private fun sittings(): List<Set<String>> {
        val all = ArrayList<HashSet<String>>()
        var before = Long.MIN_VALUE / 2
        plays.sortedBy { it.startedAt }.forEach {
            if (it.startedAt - before > TimeUnit.MINUTES.toMillis(PAUSE_MINUTES)) all.add(HashSet())
            all.last() += it.trackKey
            before = it.startedAt
        }
        return all
    }

    private companion object {
        const val TODAY_HOURS = 12L
        const val WEEK_DAYS = 7L
        const val PAUSE_MINUTES = 30L
        const val TODAY = 1.0
        const val THIS_WEEK = 0.3
        const val OFTEN = 3.0
    }
}

/** Something that ties a song to a mix; [of] is the genre or the year. */
data class MixReason(val kind: Kind, val of: String = "") {
    enum class Kind(@StringRes val text: Int) {
        ARTIST(R.string.why_artist),
        SERVER(R.string.why_server),
        TOGETHER(R.string.why_together),
        GENRE(R.string.why_genre),
        CLOSE_GENRE(R.string.why_close_genre),
        YEAR(R.string.why_year)
    }

    companion object {
        private const val MOST = 2

        /** The first two, as in "Same artist, from 2010". */
        fun say(resources: Resources, reasons: List<MixReason>): String =
            reasons.take(MOST).map { resources.getString(it.kind.text, it.of) }
                .joinToString(PageHeader.SEPARATOR).replaceFirstChar(Char::uppercase)
    }
}

/**
 * Picks songs like the seeds, by the rules of Discus Desktop. A song is in by its genre, its
 * artist, or because the server or the listening history ties it to them; never by luck.
 */
class SongMix(private val wish: MixWish, songs: List<Track>, private val rng: Random) {
    private class Profile(val artist: String, val genre: Set<String>, val year: Int)
    private class Scored(
        val track: Track,
        val artist: String,
        val score: Double,
        val why: List<MixReason>
    )

    private val songs = songs.filter { !it.isVideo }.distinctBy(::keyOf)
    private val seeds = wish.seeds.map { withGenre(it) }
    private val disliked = wish.disliked.map(::profileOf)
    private val seedArtists = seeds.mapNotNullTo(HashSet()) { s -> s.artist.ifEmpty { null } }
    private val years = seeds.map { it.year }.filter { it > 0 }
    private val together = wish.heard.together(wish.seeds)

    private val picks = ArrayList<Scored>()
    private val taken = HashMap<String, Int>()

    /** Why the picked songs are in, by their id. */
    val reasons: Map<String, List<MixReason>> get() = picks.associate { it.track.id to it.why }

    fun pick(): List<Track> {
        if (seeds.isEmpty()) return emptyList()
        val out = wish.exclude + wish.disliked.map(::keyOf)
        val left = songs.filter { keyOf(it) !in out }.mapNotNull(::rate)
            .sortedByDescending { it.score }.toMutableList()
        take(left, wish.count, capped = true)
        // More by the same artists beats a stub.
        take(left, minOf(ENOUGH, wish.count), capped = false)
        return spaced()
    }

    private fun profileOf(track: Track) =
        Profile(sortKey(track.artist), genreWords(track.genre), track.year ?: 0)

    /** A seed without a genre borrows that of its album, or else of its artist. */
    private fun withGenre(track: Track): Profile {
        val own = profileOf(track)
        if (own.genre.isNotEmpty() || own.artist.isEmpty()) return own
        val theirs = songs.filter { !it.genre.isNullOrBlank() && sortKey(it.artist) == own.artist }
        val album = sortKey(track.album)
        val same = theirs.filter { album.isNotEmpty() && sortKey(it.album) == album }
        val genre = same.ifEmpty { theirs }.groupingBy { it.genre }.eachCount()
            .maxByOrNull { it.value }?.key
        return Profile(own.artist, genreWords(genre), own.year)
    }

    private fun rate(track: Track): Scored? {
        val song = profileOf(track)
        // The nearest few seeds: the average of two kinds of music is like neither.
        val near = seeds.map { likeness(song, it) }.sortedDescending().take(NEAREST)
        val sameArtist = song.artist in seedArtists
        val similar = keyOf(track) in wish.similar
        val shared = together[trackKey(track)] ?: 0.0
        val tied = sameArtist || similar || shared > 0
        if (near.first() < CLOSE && !tied) return null
        var score = GENRE * near.average() + yearsScore(song.year) + TOGETHER * shared
        if (sameArtist) score += SAME_ARTIST
        if (similar) score += SIMILAR
        if (track.starred) {
            score += STARRED
        } else if (keyOf(track) in wish.liked) {
            score += LIKED
        }
        score -= wish.heard.tired(track) + (disliked.maxOfOrNull { against(song, it) } ?: 0.0)
        val why = listOfNotNull(
            MixReason(MixReason.Kind.ARTIST).takeIf { sameArtist },
            MixReason(MixReason.Kind.SERVER).takeIf { similar },
            MixReason(MixReason.Kind.TOGETHER).takeIf { shared > 0 },
            genreReason(track, near.first()),
            yearReason(song.year)
        )
        return Scored(track, song.artist, score + rng.nextDouble() * LUCK, why)
    }

    private fun genreReason(track: Track, nearest: Double): MixReason? {
        val genre = track.genre?.takeIf { it.isNotBlank() } ?: return null
        return when {
            nearest >= SAME_GENRE -> MixReason(MixReason.Kind.GENRE, genre)
            nearest >= CLOSE -> MixReason(MixReason.Kind.CLOSE_GENRE, genre)
            else -> null
        }
    }

    private fun yearReason(year: Int): MixReason? {
        val gap = years.takeIf { year > 0 }?.minOfOrNull { abs(it - year) } ?: return null
        return MixReason(MixReason.Kind.YEAR, "$year").takeIf { gap <= SAME_TIME }
    }

    private fun yearsScore(year: Int): Double {
        val gap = years.takeIf { year > 0 }?.minOfOrNull { abs(it - year) } ?: return 0.0
        return YEAR * (1 - minOf(gap, FAR_YEARS) / FAR_YEARS.toDouble())
    }

    private fun against(song: Profile, bad: Profile): Double {
        val artist = song.artist.isNotEmpty() && song.artist == bad.artist
        return (if (artist) BAD_ARTIST else 0.0) + BAD_GENRE * likeness(song, bad)
    }

    /** From 0 to 1 by the words of the genres. */
    private fun likeness(a: Profile, b: Profile): Double {
        val shared = a.genre.count { it in b.genre }
        return if (shared == 0) 0.0 else shared.toDouble() / (a.genre.size + b.genre.size - shared)
    }

    /** The best of what is [left]; [capped]: no artist takes over. */
    private fun take(left: MutableList<Scored>, count: Int, capped: Boolean) {
        val rest = left.iterator()
        while (picks.size < count && rest.hasNext()) {
            val next = rest.next()
            val most = if (next.artist in seedArtists) SEED_ARTIST_CAP else ARTIST_CAP
            val had = taken[next.artist] ?: 0
            if (capped && next.artist.isNotEmpty() && had >= most) continue
            taken[next.artist] = had + 1
            picks += next
            rest.remove()
        }
    }

    /** The same songs, with those of one artist apart where there are others to put between. */
    private fun spaced(): List<Track> {
        val left = picks.toMutableList()
        val order = ArrayList<Track>()
        var last = ""
        while (left.isNotEmpty()) {
            // An artist with most of what is left goes first, or their songs pile up at the end.
            val crowded = left.groupingBy { it.artist }.eachCount()
                .entries.find { it.key.isNotEmpty() && it.value * 2 > left.size }?.key
            val next = left.find { it.artist == crowded && crowded != last }
                ?: left.find { it.artist.isEmpty() || it.artist != last }
                ?: left.first()
            left.remove(next)
            order += next.track
            last = next.artist
        }
        return order
    }

    companion object {
        const val SIZE = 50
        private const val ENOUGH = 20
        private const val ARTIST_CAP = 4
        private const val SEED_ARTIST_CAP = 6
        private const val NEAREST = 3
        private const val CLOSE = 0.3
        private const val SAME_GENRE = 0.99
        private const val SAME_TIME = 2
        private const val GENRE = 2.0
        private const val YEAR = 0.4
        private const val FAR_YEARS = 20
        private const val SAME_ARTIST = 0.5
        private const val SIMILAR = 0.8
        private const val TOGETHER = 0.6
        private const val STARRED = 0.5
        private const val LIKED = 0.25
        private const val LUCK = 0.25
        private const val BAD_ARTIST = 0.8
        private const val BAD_GENRE = 0.5
        private val BETWEEN_GENRES = Regex("[ /;,|]+")

        /** The same song, whatever copy or album it is on. */
        fun keyOf(track: Track) = keyOf(track.artist, track.title, track.id)

        fun keyOf(artist: String?, title: String?, id: String): String {
            val name = sortKey(title)
            return if (name.isEmpty()) "id:$id" else "${sortKey(artist)}|$name"
        }

        /** "Indie Rock" and "Alt. Rock" are half alike, "Hip-Hop" is one word. */
        fun genreWords(genre: String?): Set<String> = genre.orEmpty().split(BETWEEN_GENRES)
            .map { word -> word.lowercase().filter { it.isLetterOrDigit() } }
            .filterTo(HashSet()) { it.isNotEmpty() && it != "music" }
    }
}
