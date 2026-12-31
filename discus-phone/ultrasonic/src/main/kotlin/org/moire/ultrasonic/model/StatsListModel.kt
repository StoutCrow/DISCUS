/*
 * StatsListModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.model

import android.content.Context
import androidx.lifecycle.LiveData
import androidx.lifecycle.asLiveData
import androidx.lifecycle.viewModelScope
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.adapters.StatRowBinder.Row
import org.moire.ultrasonic.adapters.TopRowBinder
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.discs.Belonging
import org.moire.ultrasonic.discs.Belongings
import org.moire.ultrasonic.discs.CollectionStats
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.discs.InsuranceList
import org.moire.ultrasonic.discs.PlayMonths
import org.moire.ultrasonic.discs.StatTitle
import org.moire.ultrasonic.discs.TitleFacts
import org.moire.ultrasonic.discs.TitleShelf
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.BelongingSheets
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PlayHistory
import org.moire.ultrasonic.service.YearGame
import org.moire.ultrasonic.service.YearGames
import org.moire.ultrasonic.service.YearInMusic
import org.moire.ultrasonic.service.YearMedia
import org.moire.ultrasonic.service.YearTop
import org.moire.ultrasonic.service.toTrack
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.util.SongText

/** Year in music, and the stats of the movies, shows and games on the shelves. */
@Suppress("LongParameterList") // Koin puts them in
class StatsListModel(
    private val context: Context,
    activeServerProvider: ActiveServerProvider,
    musicServiceFactory: MusicServiceFactory,
    communicationError: CommunicationError,
    private val history: PlayHistory,
    private val tracks: HistoryTracks,
    private val shelf: TitleShelf,
    private val months: PlayMonths,
    private val discs: DiscShelf,
    private val belongings: Belongings
) : GenericListModel(context, activeServerProvider, musicServiceFactory, communicationError) {
    /** A page of the year [chosen], which is null when there is nothing to show at all. */
    data class YearPage(val years: List<Int>, val chosen: Int?, val rows: List<Identifiable>)

    private val chosen = MutableStateFlow<Int?>(null)
    private val monthsRead = MutableStateFlow(0)

    var topSongs: List<Track> = emptyList()
        private set

    val year: LiveData<YearPage> by lazy {
        val media = combine(shelf.state, monthsRead) { state, _ ->
            val stats = CollectionStats.of(state)
            YearGames(stats, months.games) to YearMedia(stats)
        }
        combine(history.since(0), media, chosen, ::yearPage).conflate()
            .flowOn(Dispatchers.IO).asLiveData()
    }

    val collection: LiveData<List<Identifiable>> by lazy {
        combine(shelf.state, belongings.state, discs.state, monthsRead) { titles, notes, owned, _ ->
            loans(notes) +
                value(InsuranceList(context.resources, owned.owned, titles.titles, notes)) +
                rows(CollectionStats.of(titles))
        }
            .flowOn(Dispatchers.IO).asLiveData()
    }

    init {
        history.shared.refresh()
        viewModelScope.launch(Dispatchers.IO) {
            shelf.refresh()
            discs.refresh()
            belongings.refresh()
            months.refresh()
            monthsRead.value++
        }
    }

    private fun loans(notes: Belongings.State): List<Identifiable> {
        if (notes.loans.isEmpty()) return emptyList()
        val sheets = BelongingSheets(context, { notes }, {})
        return listOf(Section(R.string.loan_lent, "", null)) + notes.loans.map {
            Row("loan ${it.key}", it.thing.title, details = sheets.said(it), thing = it)
        }
    }

    private fun value(list: InsuranceList): List<Identifiable> {
        val about = list.total ?: context.getString(R.string.loan_value_hint)
        return listOf(Section(R.string.loan_value, about, R.string.loan_save_list))
    }

    /** The insurance list, as a page. */
    fun insurance(): String = InsuranceList(
        context.resources,
        discs.state.value.owned,
        shelf.state.value.titles,
        belongings.state.value
    ).html(LocalDate.now())

    fun isBack(loan: Belonging) = launchWithErrorHandler {
        withContext(Dispatchers.IO) { belongings.takeAway(loan) }
    }

    fun choose(year: Int) {
        chosen.value = year
    }

    private fun yearPage(
        plays: List<PlayRow>,
        media: Pair<YearGames, YearMedia>,
        wanted: Int?
    ): YearPage {
        val (games, allMedia) = media
        val zone = ZoneId.systemDefault()
        val years =
            (YearInMusic.years(plays, zone) + games.years + allMedia.years).sortedDescending()
        val shown = wanted?.takeIf { it in years } ?: years.firstOrNull()
            ?: return YearPage(years, null, listOf(Section(R.string.year_none, "", null)))
        val music = YearInMusic.of(plays, shown, LocalDate.now(zone), zone)
        val rows = buildList {
            val finished = allMedia.finishedIn(shown)
            val inProgress = allMedia.inProgressIn(shown)
            if (finished.isNotEmpty() || inProgress.isNotEmpty()) {
                add(
                    Section(
                        R.string.year_media_summary,
                        context.getString(
                            R.string.year_media_counts,
                            finished.size,
                            inProgress.size
                        ),
                        null
                    )
                )
                (finished + inProgress).filter {
                    it.kind !=
                        org.moire.ultrasonic.discs.TitleKind.GAME
                }
                    .forEach { add(row("media $shown", it, it.day?.let(TitleText::day).orEmpty())) }
            }
            music?.let { addAll(rows(it)) }
            val played = games.of(shown)
            if (played.isNotEmpty()) {
                val since = games.since?.let {
                    context.getString(R.string.year_games_since, TitleText.day(it))
                }
                add(Section(R.string.year_games, since.orEmpty(), null))
                played.forEach { add(row(it)) }
            }
        }
        return YearPage(years, shown, rows)
    }

    private fun rows(music: YearInMusic): List<Identifiable> = buildList {
        topSongs = tracks.of(music.topSongs.map { it.play })
        val facts = SongText.line(
            length(music.playedMs),
            count(R.plurals.n_plays, music.plays),
            count(R.plurals.year_days, music.days),
            count(R.plurals.year_songs, music.songs),
            count(R.plurals.year_artists, music.artists)
        )
        val late = if (music.startedLate) {
            "\n" + context.getString(R.string.year_from, TitleText.day(music.from))
        } else {
            ""
        }
        add(Section(R.string.history_listened, facts + late, null))
        if (music.topArtists.isNotEmpty()) {
            add(Section(R.string.history_top_artists, "", null))
            music.topArtists.forEach { add(row(it, SongText.artists(it.play.artist), null, true)) }
        }
        add(Section(R.string.history_top_songs, "", R.string.history_play))
        music.topSongs.forEach { add(row(it, it.play.title.orEmpty(), it.artist, false)) }
        if (music.topAlbums.isNotEmpty()) add(Section(R.string.year_albums, "", null))
        music.topAlbums.forEach {
            val by = it.artist?.let(SongText::artists) ?: context.getString(R.string.year_various)
            val plays = count(R.plurals.n_plays, it.plays)
            add(Row("album ${it.play.startedAt}", it.play.album.orEmpty(), plays, by))
        }
        add(Section(if (music.byDay) R.string.year_by_day else R.string.year_by_month, "", null))
        val most = music.parts.maxOf { it.playedMs }.coerceAtLeast(1)
        val names = DateTimeFormatter.ofPattern(if (music.byDay) "d MMMM" else "LLLL")
        music.parts.forEach {
            val part = it.playedMs.toFloat() / most
            add(Row("part", it.start.format(names), length(it.playedMs), part = part))
        }
    }

    private fun row(top: YearTop, name: String, by: String?, artist: Boolean) = TopRowBinder.Row(
        name = name,
        details = SongText.line(by?.let(SongText::artists), count(R.plurals.n_plays, top.plays)),
        track = tracks.of(listOf(top.play)).firstOrNull() ?: top.play.toTrack(),
        artist = artist
    )

    private fun row(game: YearGame): Row {
        val status = game.title.facts.takeIf { game.hasStatus }
            ?.copy(times = emptyList(), rating = null)
        return Row(
            "game ${game.title.year}",
            game.title.name,
            if (game.minutes > 0) length(TimeUnit.MINUTES.toMillis(game.minutes)) else "",
            SongText.line(
                game.title.year,
                status?.let { TitleText.line(context.resources, game.title.kind, it) },
                game.title.day?.takeIf { game.hasStatus }?.let(TitleText::day)
            )
        )
    }

    private fun rows(stats: CollectionStats): List<Identifiable> = buildList {
        fun add(title: Int, all: List<StatTitle>, value: (StatTitle) -> String) {
            if (all.isEmpty()) return
            add(Section(title, "", null))
            all.forEach { add(row("$title", it, value(it))) }
        }
        add(R.string.stats_played, stats.mostPlayed) {
            length(TimeUnit.MINUTES.toMillis(it.minutes))
        }
        add(R.string.stats_rated, stats.bestRated) { rating(it) }
        if (stats.finished.isNotEmpty()) add(Section(R.string.stats_finished, "", null))
        val month = DateTimeFormatter.ofPattern("LLLL yyyy")
        stats.finished.forEach { (at, all) ->
            val name = at?.format(month) ?: context.getString(R.string.stats_no_date)
            add(Row("month", name, isHeading = true))
            all.forEach { add(row("finished", it, it.day?.let(TitleText::day).orEmpty())) }
        }
        if (isEmpty()) {
            add(Section(R.string.stats_title, context.getString(R.string.stats_none), null))
        }
    }

    private fun row(place: String, title: StatTitle, value: String) = Row(
        "$place ${title.kind} ${title.year}",
        title.name,
        value,
        SongText.line(title.year, context.getString(R.string.stats_tv).takeIf { title.isTv })
    )

    private fun rating(title: StatTitle) =
        TitleText.line(context.resources, title.kind, TitleFacts(rating = title.facts.rating))

    private fun count(id: Int, count: Int) = context.resources.getQuantityString(id, count, count)

    private fun length(ms: Long) =
        SongText.length(context.resources, TimeUnit.MILLISECONDS.toSeconds(ms)).orEmpty()
}
