/*
 * AirModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.model

import android.content.Context
import androidx.annotation.StringRes
import androidx.lifecycle.LiveData
import androidx.lifecycle.ViewModel
import androidx.lifecycle.asLiveData
import androidx.lifecycle.viewModelScope
import java.io.IOException
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.emitAll
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.AirRowBinder.Row
import org.moire.ultrasonic.air.AirPlayer
import org.moire.ultrasonic.air.AirStore
import org.moire.ultrasonic.air.Airwaves
import org.moire.ultrasonic.air.Episode
import org.moire.ultrasonic.air.EpisodePlace
import org.moire.ultrasonic.air.NotOnAirException
import org.moire.ultrasonic.air.Show
import org.moire.ultrasonic.air.Station
import org.moire.ultrasonic.util.SongText
import timber.log.Timber

/** The page Radio and podcasts: what is saved, what was found, or one podcast. */
class AirModel(
    private val context: Context,
    private val airwaves: Airwaves,
    private val store: AirStore,
    val player: AirPlayer
) : ViewModel() {
    /** [stations] and [shows] are null when nothing was looked for. */
    private data class Look(
        val isRadio: Boolean = true,
        val asked: String = "",
        val stations: List<Station>? = null,
        val shows: List<Show>? = null,
        val show: Show? = null,
        @StringRes val status: Int? = null
    )

    /** [action] is what the button beside the heading does. */
    data class Page(
        val isRadio: Boolean,
        val heading: String,
        val status: String,
        @StringRes val action: Int,
        val canFind: Boolean,
        val canGoBack: Boolean,
        val rows: List<Row>
    )

    private val look = MutableStateFlow(Look())
    private var job: Job? = null

    val page: LiveData<Page> by lazy {
        // The files of the store are read here, away from the screen.
        flow { emitAll(combine(look, store.state, ::pageOf)) }.flowOn(Dispatchers.IO).asLiveData()
    }

    fun choose(isRadio: Boolean) {
        job?.cancel()
        look.value = Look(isRadio)
    }

    /** From a podcast to what was found, and from there to what is saved. */
    fun goBack() {
        job?.cancel()
        look.update {
            if (it.show != null) {
                it.copy(show = null, status = null)
            } else {
                Look(it.isRadio)
            }
        }
    }

    fun find(query: String) {
        if (query.isBlank()) return
        val asked = query.trim()
        ask(R.string.air_searching) {
            if (look.value.isRadio) {
                val found = airwaves.stations(asked)
                look.update { it.copy(asked = asked, stations = found) }
            } else {
                val found = airwaves.shows(asked)
                look.update { it.copy(asked = asked, shows = found, show = null) }
            }
        }
    }

    fun add(address: String) {
        if (address.isBlank()) return
        if (look.value.isRadio) {
            ask(R.string.air_waiting) {
                val station = airwaves.station(address)
                store.keep(station, true)
                look.update { it.copy(stations = null) }
                withContext(Dispatchers.Main) { player.play(station) }
            }
        } else {
            val feed = address.trim().let { if ("://" in it) it else "https://$it" }
            ask(R.string.air_reading) {
                val show = store.subscribe(airwaves.feed(feed))
                look.update { it.copy(show = show) }
            }
        }
    }

    /** Runs [work] away from the screen and tells how it went. */
    private fun ask(@StringRes meanwhile: Int, work: suspend () -> Unit) {
        job?.cancel()
        look.update { it.copy(status = meanwhile) }
        job = viewModelScope.launch(Dispatchers.IO) {
            val status = try {
                work()
                null
            } catch (e: NotOnAirException) {
                Timber.i(e, "Not a station or podcast")
                when (e.reason) {
                    NotOnAirException.Reason.NO_FEED -> R.string.air_no_feed
                    NotOnAirException.Reason.NO_STREAM -> R.string.air_no_stream
                    NotOnAirException.Reason.NOT_WEB -> R.string.air_not_web
                }
            } catch (e: IOException) {
                Timber.i(e, "Radio or podcast not reached")
                val isKept = look.value.show?.episodes?.isNotEmpty() == true
                if (isKept) R.string.air_failed_kept else R.string.air_failed
            }
            look.update { it.copy(status = status) }
        }
    }

    fun onRow(thing: Any) {
        when (thing) {
            is Station -> player.play(thing)
            is Episode -> look.value.show?.let { player.play(it, thing) }
            is Show -> open(thing)
        }
    }

    /** Shows what is known at once, then reads the feed again. */
    private fun open(show: Show) {
        look.update { it.copy(show = store.state.value.show(show.feed) ?: show) }
        ask(R.string.air_reading) {
            val fresh = airwaves.feed(show.feed).let { it.copy(art = it.art ?: show.art) }
            val isMine = store.state.value.show(show.feed) != null
            val new = if (isMine) store.subscribe(fresh) else fresh
            look.update { if (it.show?.feed == show.feed) it.copy(show = new) else it }
        }
    }

    fun onRowAction(thing: Any) = change {
        val state = store.state.value
        when (thing) {
            is Station -> store.keep(thing, !state.isSaved(thing))

            is Episode -> look.value.show?.let {
                val isPlayed = state.place(it.feed, thing)?.isPlayed == true
                store.setPlayed(it.feed, thing, !isPlayed)
            }
        }
    }

    fun subscribe(isMine: Boolean) = change {
        val show = look.value.show ?: return@change
        if (isMine) store.subscribe(show) else store.unsubscribe(show.feed)
    }

    private fun change(work: () -> Unit) {
        viewModelScope.launch(Dispatchers.IO) { work() }
    }

    private val Look.isFound get() = if (isRadio) stations != null else shows != null

    private fun pageOf(look: Look, state: AirStore.State): Page {
        val rows = rowsOf(look, state)
        return Page(
            look.isRadio,
            heading(look),
            look.status?.let(context::getString) ?: about(look, rows.size),
            when {
                look.show == null -> R.string.air_add
                state.show(look.show.feed) == null -> R.string.air_subscribe
                else -> R.string.air_unsubscribe
            },
            canFind = look.show == null,
            canGoBack = look.isFound || look.show != null,
            rows = rows
        )
    }

    private fun rowsOf(look: Look, state: AirStore.State): List<Row> = when {
        look.isRadio -> (look.stations ?: state.stations).map { row(it, state.isSaved(it)) }

        look.show != null -> look.show.episodes.map {
            row(look.show, it, state.place(look.show.feed, it))
        }

        else -> (look.shows ?: state.shows).map {
            Row("show " + it.feed, it, it.title, it.author, it.art.orEmpty())
        }
    }

    private fun heading(look: Look): String = look.show?.title ?: when {
        look.isFound -> context.getString(R.string.air_found, look.asked)
        look.isRadio -> context.getString(R.string.air_saved)
        else -> context.getString(R.string.air_yours)
    }

    /** What there is, or why there is nothing. */
    private fun about(look: Look, count: Int): String = when {
        look.show != null && count > 0 -> SongText.line(
            look.show.author.ifEmpty { null },
            context.resources.getQuantityString(R.plurals.air_episodes, count, count)
        )

        count > 0 -> ""

        look.show != null -> context.getString(R.string.air_no_episodes)

        look.isFound -> context.getString(R.string.air_nothing)

        look.isRadio -> context.getString(R.string.air_no_stations)

        else -> context.getString(R.string.air_no_shows)
    }

    private fun row(station: Station, isSaved: Boolean) = Row(
        "station " + station.url,
        station,
        station.name,
        station.about,
        station.art.orEmpty(),
        if (isSaved) R.drawable.player_heart_full else R.drawable.player_heart,
        context.getString(
            if (isSaved) R.string.air_drop_station else R.string.air_save_station,
            station.name
        )
    )

    private fun row(show: Show, episode: Episode, place: EpisodePlace?): Row {
        val isPlayed = place?.isPlayed == true && place.seconds == 0
        return Row(
            "episode ${show.feed} ${episode.id}",
            episode,
            episode.title,
            SongText.line(
                episode.published?.let(::day),
                left(episode, place?.seconds ?: 0),
                context.getString(R.string.air_played).takeIf { isPlayed }
            ),
            null,
            if (isPlayed) R.drawable.ic_air_played else R.drawable.ic_air_new,
            context.getString(
                if (isPlayed) R.string.air_mark_new else R.string.air_mark_played,
                episode.title
            )
        )
    }

    private fun left(episode: Episode, at: Int): String? {
        fun minutes(s: Int) = TimeUnit.SECONDS.toMinutes(s.toLong()).toInt().coerceAtLeast(1)
        return when {
            episode.seconds <= 0 -> null

            at in 1 until episode.seconds ->
                context.getString(R.string.air_min_left, minutes(episode.seconds - at))

            else -> context.getString(R.string.air_min, minutes(episode.seconds))
        }
    }

    private fun day(day: LocalDate): String {
        val isThisYear = day.year == LocalDate.now().year
        return day.format(DateTimeFormatter.ofPattern(if (isThisYear) "d MMM" else "d MMM yyyy"))
    }
}
