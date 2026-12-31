/*
 * YearInMusic.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.temporal.ChronoUnit
import kotlin.math.abs
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.discs.CollectionStats
import org.moire.ultrasonic.discs.PlayMonths
import org.moire.ultrasonic.discs.StatTitle
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleStatus
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.discs.normed

/** Something of the year by its latest [play]; [artist] is null for an album of several. */
data class YearTop(val play: PlayRow, val plays: Int, val artist: String? = play.artist)

/** The time listened in a day or, dated the first of it, a month. */
data class YearPart(val start: LocalDate, val playedMs: Long)

/**
 * One year of listening on every device, counted as Disctop does (its docs/stats.md). [from] and
 * [to] are the days the figures can speak for.
 */
data class YearInMusic(
    val year: Int,
    val from: LocalDate,
    val to: LocalDate,
    val startedLate: Boolean,
    val plays: Int,
    val playedMs: Long,
    val days: Int,
    val songs: Int,
    val artists: Int,
    val topSongs: List<YearTop>,
    val topArtists: List<YearTop>,
    val topAlbums: List<YearTop>,
    val byDay: Boolean,
    val parts: List<YearPart>
) {
    companion object {
        private const val TOP = 10
        private const val TOP_ALBUMS = 5
        private const val LATE_DAYS = 7L
        private const val MOST_DAYS = 31
        private val SHARED_TITLES =
            listOf("greatest hits", "best of", "the essential", "collection", "singles")

        private fun dayOf(play: PlayRow, zone: ZoneId): LocalDate =
            Instant.ofEpochMilli(play.startedAt).atZone(zone).toLocalDate()

        fun years(all: List<PlayRow>, zone: ZoneId): Set<Int> =
            all.mapTo(HashSet()) { dayOf(it, zone).year }

        /** Null when nothing was played that year. [all] is the whole history. */
        fun of(all: List<PlayRow>, year: Int, today: LocalDate, zone: ZoneId): YearInMusic? {
            // Oldest first: which plays are the same song depends on it.
            val plays = all.filter { dayOf(it, zone).year == year }
                .distinctBy { it.startedAt to it.title }
                .sortedWith(compareBy({ it.startedAt }, { it.title.orEmpty() }))
            if (plays.isEmpty()) return null
            val first = LocalDate.of(year, 1, 1)
            val began = dayOf(all.minBy { it.startedAt }, zone)
            val startedLate = began >= first.plusDays(LATE_DAYS)
            val from = if (startedLate) began else first
            val end = minOf(today, first.plusYears(1).minusDays(1))
            // The clock of another device can be ahead.
            val to = maxOf(end, dayOf(plays.last(), zone))
            val byDay = ChronoUnit.DAYS.between(from, to) < MOST_DAYS
            val songs = songsOf(plays)
            val artists = plays.filter { !it.artist.isNullOrBlank() }
                .groupBy { normed(it.artist.orEmpty()) }.entries
                .sortedWith(compareBy({ -it.value.size }, { it.key }))
                .map { YearTop(it.value.last(), it.value.size) }
            return YearInMusic(
                year, from, to, startedLate,
                plays = plays.size,
                playedMs = plays.sumOf { it.playedMs },
                days = plays.distinctBy { dayOf(it, zone) }.size,
                songs = songs.size,
                artists = artists.size,
                topSongs = songs.take(TOP),
                topArtists = artists.take(TOP),
                topAlbums = albumsOf(plays).take(TOP_ALBUMS),
                byDay = byDay,
                parts = partsOf(plays, from, to, byDay, zone)
            )
        }

        private fun partsOf(
            plays: List<PlayRow>,
            from: LocalDate,
            to: LocalDate,
            byDay: Boolean,
            zone: ZoneId
        ): List<YearPart> {
            fun start(day: LocalDate) = if (byDay) day else day.withDayOfMonth(1)
            val spent = plays.groupBy { start(dayOf(it, zone)) }
                .mapValues { (_, all) -> all.sumOf { it.playedMs } }
            return generateSequence(start(from)) {
                if (byDay) it.plusDays(1) else it.plusMonths(1)
            }.takeWhile { it <= to }.map { YearPart(it, spent[it] ?: 0) }.toList()
        }

        private fun albumsOf(plays: List<PlayRow>) = plays.filter { !it.album.isNullOrBlank() }
            .groupBy { play ->
                val album = play.album.orEmpty()
                // Many artists have an album of such a name.
                val isShared = SHARED_TITLES.any { album.contains(it, ignoreCase = true) }
                normed(album) to if (isShared) normed(play.artist.orEmpty()) else ""
            }.entries
            .sortedWith(compareBy({ -it.value.size }, { it.key.first }, { it.key.second }))
            .map { (_, all) ->
                val isOne = all.distinctBy { normed(it.artist.orEmpty()) }.size == 1
                YearTop(all.last(), all.size, all.last().artist.takeIf { isOne })
            }

        private fun songsOf(plays: List<PlayRow>): List<YearTop> {
            val groups = SongGroups()
            return plays.groupBy(groups::add).values
                .map { YearTop(it.last(), it.size) }
                .sortedWith(compareBy({ -it.plays }, { -it.play.startedAt }))
        }
    }

    /** Which plays are of the same song: by the server's id with the title, else by its words. */
    private class SongGroups {
        private val ids = HashMap<Pair<String, String>, Int>()
        private val texts = HashMap<List<String>, ArrayList<Pair<Int, Int>>>()
        private var count = 0

        private fun clean(text: String?) = text.orEmpty().trim().uppercase()

        fun add(play: PlayRow): Int {
            val id = (play.trackId to clean(play.title)).takeUnless { isSdTrackId(play.trackId) }
            val words = listOf(clean(play.title), clean(play.artist), clean(play.album))
            val length = play.durationSec ?: 0
            val alike = texts.getOrPut(words, ::ArrayList)
            val group = id?.let(ids::get)
                ?: alike.firstOrNull { abs(it.first - length) <= SAME_LENGTH_S }?.second
                ?: count++
            id?.let { ids.putIfAbsent(it, group) }
            if (alike.none { it.first == length }) alike += length to group
            return group
        }
    }
}

private const val SAME_LENGTH_S = 3

/** A game of the year: how long it was played in it, and its status if it got that in the year. */
data class YearGame(val title: StatTitle, val minutes: Long, val hasStatus: Boolean)

/** The games of each year, from the play times a PC wrote down and the statuses. */
class YearGames(private val stats: CollectionStats, private val months: List<PlayMonths.Game>) {
    private val lines = stats.titles.associateWith { PlayMonths.of(months, it, stats.titles) }

    /** The first day a play time was written down. */
    val since: LocalDate? = months.minOfOrNull { it.since }?.let(TitleText::day)

    val years: Set<Int> by lazy {
        val told = months.flatMap { it.months.keys }.mapNotNull { it.take(YEAR).toIntOrNull() }
        val days = stats.titles.mapNotNull { it.day?.year }
        (told + days).filterTo(HashSet()) { of(it).isNotEmpty() }
    }

    fun of(year: Int): List<YearGame> = lines.mapNotNull { (title, line) ->
        val minutes = line?.minutesIn(year) ?: 0
        val hasStatus = title.facts.status in TOLD && title.day?.year == year
        YearGame(title, minutes, hasStatus)
            .takeIf { title.kind == TitleKind.GAME && (minutes > 0 || hasStatus) }
    }.sortedWith(
        compareByDescending<YearGame> { it.minutes }
            .thenByDescending { it.title.facts.rating ?: 0 }
            .thenBy(CollectionStats.BY_NAME) { it.title }
    ).take(MOST)

    private companion object {
        const val YEAR = 4
        const val MOST = 10
        val TOLD = setOf(
            TitleStatus.STARTED.word,
            TitleStatus.FINISHED.word,
            TitleStatus.STOPPED.word
        )
    }
}

/** Unified Year in Media summary across Movies & TV, Games, Books & Comics, and Board Games. */
class YearMedia(private val stats: CollectionStats) {
    val years: Set<Int> by lazy {
        stats.titles.mapNotNull { title ->
            title.day?.year?.takeIf { title.kind.hasStatus && title.facts.status != null }
        }.toSet()
    }

    fun finishedIn(year: Int): List<StatTitle> = stats.titles.filter {
        it.kind.hasStatus &&
            it.facts.status == TitleStatus.FINISHED.word &&
            it.day?.year == year
    }.sortedWith(compareByDescending<StatTitle> { it.day }.then(CollectionStats.BY_NAME))

    fun inProgressIn(year: Int): List<StatTitle> = stats.titles.filter {
        it.kind.hasStatus &&
            it.facts.status == TitleStatus.STARTED.word &&
            (it.day == null || it.day.year == year)
    }.sortedWith(CollectionStats.BY_NAME)
}
