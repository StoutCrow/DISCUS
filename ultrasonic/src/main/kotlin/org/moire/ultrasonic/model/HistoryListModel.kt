/*
 * HistoryListModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.content.Context
import androidx.annotation.StringRes
import androidx.lifecycle.LiveData
import androidx.lifecycle.asLiveData
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.map
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.adapters.TopRowBinder
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.service.ListeningStats
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PlayHistory
import org.moire.ultrasonic.service.SharedHistory
import org.moire.ultrasonic.service.toTrack
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.util.SongText

enum class HistoryPeriod(@StringRes val title: Int, private val days: Long?) {
    WEEK(R.string.history_week, 7),
    MONTH(R.string.history_month, 30),
    YEAR(R.string.history_year, 365),
    ALL(R.string.history_all, null);

    fun start(now: Long): Long = days?.let { now - TimeUnit.DAYS.toMillis(it) } ?: 0
}

/** The Listening history page: how much was played, what the most, and what last. */
class HistoryListModel(
    private val applicationContext: Context,
    activeServerProvider: ActiveServerProvider,
    musicServiceFactory: MusicServiceFactory,
    communicationError: CommunicationError,
    private val history: PlayHistory,
    private val tracks: HistoryTracks
) : GenericListModel(
    applicationContext,
    activeServerProvider,
    musicServiceFactory,
    communicationError
) {
    private val shared = history.shared
    val period = MutableStateFlow(HistoryPeriod.MONTH)

    var topSongs: List<Track> = emptyList()
        private set
    var recent: List<Track> = emptyList()
        private set

    @OptIn(ExperimentalCoroutinesApi::class)
    val page: LiveData<List<Identifiable>> by lazy {
        period.flatMapLatest { chosen ->
            history.since(chosen.start(System.currentTimeMillis()))
                .combine(shared.state) { plays, state -> plays to state }.conflate()
                .map { (plays, state) -> rows(ListeningStats(plays), state) }
        }.flowOn(Dispatchers.IO).asLiveData()
    }

    init {
        shared.refresh()
    }

    val isShared: Boolean get() = HistorySharing.folder.isNotEmpty()

    /** Shares the history through the folder at [tree], or no longer when it is empty. */
    fun share(tree: String) {
        HistorySharing.folder = tree
        shared.refresh()
    }

    fun clear() = history.clear()

    private fun rows(stats: ListeningStats, state: SharedHistory.State): List<Identifiable> =
        buildList {
            topSongs = tracksOf(stats.topSongs.take(MOST_PLAYED).map { it.play })
            recent = tracksOf(stats.recent.take(MOST_RECENT))
            add(Section(R.string.history_listened, summary(stats), null))
            add(Section(R.string.year_title, text(R.string.year_about), R.string.year_open))
            if (stats.songs > 0) addAll(played(stats))
            add(sharing(state))
        }

    private fun text(@StringRes id: Int) = applicationContext.getString(id)

    private fun sharing(state: SharedHistory.State): Section {
        val details = when {
            state.folder == null -> applicationContext.getString(R.string.history_not_shared)

            state.failed -> applicationContext.getString(R.string.history_folder_gone)

            state.devices.isEmpty() ->
                applicationContext.getString(R.string.history_shared_alone, state.folder)

            else -> applicationContext.getString(
                R.string.history_shared_with,
                state.devices.joinToString()
            )
        }
        val action = if (state.folder == null) R.string.history_share else R.string.history_sharing
        return Section(R.string.history_devices, details, action)
    }

    private fun played(stats: ListeningStats): List<Identifiable> = buildList {
        if (stats.topArtists.isNotEmpty()) {
            add(Section(R.string.history_top_artists, "", null))
            stats.topArtists.take(SHOWN).forEach { add(row(it, artist = true)) }
        }
        add(Section(R.string.history_top_songs, "", R.string.history_play))
        stats.topSongs.take(SHOWN).forEach { add(row(it, artist = false)) }
        add(Section(R.string.history_recent, "", R.string.history_clear))
        addAll(recent)
    }

    private fun summary(stats: ListeningStats): String {
        if (stats.songs == 0) return applicationContext.getString(R.string.history_none)
        return SongText.line(length(stats.playedMs), plays(stats.songs))
    }

    private fun row(top: ListeningStats.Top, artist: Boolean): TopRowBinder.Row {
        val play = top.play
        return TopRowBinder.Row(
            name = if (artist) SongText.artists(play.artist) else play.title.orEmpty(),
            details = if (artist) {
                SongText.line(plays(top.plays), length(top.playedMs))
            } else {
                SongText.line(SongText.artists(play.artist), plays(top.plays))
            },
            track = tracksOf(listOf(play)).firstOrNull() ?: play.toTrack(),
            artist = artist
        )
    }

    private fun length(ms: Long) =
        SongText.length(applicationContext.resources, TimeUnit.MILLISECONDS.toSeconds(ms))

    private fun plays(count: Int) =
        applicationContext.resources.getQuantityString(R.plurals.n_plays, count, count)

    private fun tracksOf(plays: List<PlayRow>) = tracks.of(plays)

    private companion object {
        const val SHOWN = 5
        const val MOST_PLAYED = 50
        const val MOST_RECENT = 100
    }
}
