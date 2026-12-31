/*
 * DiaryModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.model

import android.content.Context
import android.net.Uri
import androidx.lifecycle.LiveData
import androidx.lifecycle.MutableLiveData
import androidx.lifecycle.ViewModel
import androidx.lifecycle.asLiveData
import androidx.lifecycle.viewModelScope
import java.io.IOException
import java.time.LocalDate
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.AirRowBinder.Row
import org.moire.ultrasonic.adapters.PictureRowBinder
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.adapters.ShelfHeading
import org.moire.ultrasonic.diary.Diary
import org.moire.ultrasonic.diary.DiaryEvent
import org.moire.ultrasonic.diary.DiaryPhoto
import org.moire.ultrasonic.diary.DiarySong
import org.moire.ultrasonic.diary.DiaryTracks
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.SongText
import timber.log.Timber

/** The list of concerts and events, and the page of one. */
class DiaryModel(
    private val context: Context,
    private val diary: Diary,
    private val finder: DiaryTracks
) : ViewModel() {
    private val tracks = MutableStateFlow<List<Track?>>(emptyList())
    private var trackJob: Job? = null
    private var trackEventId: String? = null

    /** Set when something could not be saved. */
    val failed = MutableLiveData<Boolean>()

    fun clearFailed() {
        failed.value = false
    }

    val list: LiveData<List<Identifiable>> by lazy {
        diary.state.map(::rows).flowOn(Dispatchers.Default).asLiveData()
    }

    init {
        viewModelScope.launch(Dispatchers.IO) { diary.refresh() }
    }

    fun look() = change { refresh() }

    fun entry(id: String) = diary.state.value.entries.find { it.event.id == id }

    /** The rows of one event; null when it is there no more. */
    fun page(id: String): LiveData<List<Identifiable>?> {
        val entry = diary.state.map { all -> all.entries.find { it.event.id == id } }
            .distinctUntilChanged()
        if (trackEventId != id) {
            tracks.value = emptyList()
            trackEventId = id
        }
        trackJob?.cancel()
        trackJob = viewModelScope.launch(Dispatchers.IO) {
            entry.map { it?.songs.orEmpty() to it?.event?.artist }.distinctUntilChanged()
                .collect { (songs, by) -> tracks.value = finder.find(songs, by) }
        }
        return combine(entry, tracks) { one, found -> one?.let { page(it, found) } }
            .flowOn(Dispatchers.Default).asLiveData()
    }

    /** What of the songs plays here, and which of those [song] is. */
    fun playable(song: Int): Pair<List<Track>, Int> {
        val found = tracks.value
        val index = song.coerceIn(0, found.size)
        return found.filterNotNull() to found.take(index).count { it != null }
    }

    private fun rows(state: Diary.State): List<Identifiable> {
        val today = LocalDate.now()
        val (ahead, been) = state.entries.partition { it.event.isAhead(today) }
        val count = state.entries.size
        val about = if (count == 0) {
            context.getString(R.string.diary_none)
        } else {
            context.resources.getQuantityString(R.plurals.n_events, count, count)
        }
        return buildList {
            add(Section(R.string.diary_title, about, R.string.title_add))
            if (ahead.isNotEmpty()) add(ShelfHeading(context.getString(R.string.diary_ahead)))
            // The next one first.
            ahead.asReversed().forEach { add(row(it)) }
            been.groupBy {
                it.event.date?.take(YEAR)?.takeIf { y -> y.length == YEAR && y.all(Char::isDigit) }
            }.forEach { (year, all) ->
                add(ShelfHeading(year ?: context.getString(R.string.diary_no_date)))
                all.forEach { add(row(it)) }
            }
        }
    }

    private fun row(entry: Diary.Entry): Row {
        val event = entry.event
        val picture = entry.pictures.firstOrNull { it.file != null }?.file
        return Row(
            "event ${event.id}",
            event,
            event.name,
            SongText.line(
                event.artist.takeIf { event.title != null },
                dates(event),
                SongText.line(event.venue, event.city),
                stars(event)
            ),
            picture?.toString()
        )
    }

    private fun dates(event: DiaryEvent): String? {
        val first = DiaryEvent.shown(event.date)
        val last = DiaryEvent.shown(event.endDate)
        return if (first != null && last != null) "$first \u2013 $last" else first ?: last
    }

    private fun stars(event: DiaryEvent) = event.rating?.let {
        context.getString(R.string.title_stars, "${it / 2f}".removeSuffix(".0"))
    }

    private fun page(entry: Diary.Entry, found: List<Track?>): List<Identifiable> = buildList {
        val event = entry.event
        add(Section(R.string.diary_about, about(event), R.string.disc_edit))
        val songs = entry.songs
        val count = context.resources.getQuantityString(R.plurals.n_songs, songs.size, songs.size)
        val about = if (songs.isEmpty()) context.getString(R.string.diary_no_songs) else count
        add(Section(R.string.diary_songs, about, R.string.disc_edit))
        songs.forEachIndexed { at, song -> add(row(at, song, found.getOrNull(at) != null)) }
        val none = context.getString(R.string.diary_no_pictures).takeIf { entry.pictures.isEmpty() }
        add(Section(R.string.diary_pictures, none.orEmpty(), R.string.title_add))
        entry.pictures.forEach { add(PictureRowBinder.Row(it)) }
    }

    private fun row(at: Int, song: DiarySong, isFound: Boolean): Row {
        val encore = context.getString(R.string.diary_encore).takeIf { song.isEncore }
        return Row(
            "song $at",
            at,
            "${at + 1}. ${song.title}",
            SongText.line(song.artist, encore),
            null,
            R.drawable.media_start.takeIf { isFound },
            if (isFound) context.getString(R.string.diary_play, song.title.orEmpty()) else ""
        )
    }

    private fun about(event: DiaryEvent): String {
        val kind = KINDS[event.kind]?.let(context::getString) ?: event.kind
        fun said(id: Int, text: String?) = text?.let { context.getString(id, it) }
        return listOf(
            SongText.line(kind, event.artist.takeIf { event.title != null }, stars(event)),
            SongText.line(dates(event), event.venue, event.city),
            SongText.line(said(R.string.diary_seat_is, event.seat), event.price),
            said(R.string.diary_with_is, event.with),
            event.notes
        ).filterNot(String?::isNullOrEmpty).joinToString("\n")
    }

    /** [then] gets the event as it was saved. */
    fun save(event: DiaryEvent, then: (DiaryEvent) -> Unit = {}) = viewModelScope.launch {
        val valid = validated(event)
        if (valid == null) {
            failed.value = true
            return@launch
        }
        var saved: DiaryEvent? = null
        change { saved = save(valid) }.join()
        saved?.let(then)
    }

    fun save(event: String, songs: List<DiarySong>) {
        if (event.isBlank()) return
        val validSongs = songs.filter { it.title.isNotBlank() }
        change { save(event, validSongs) }
    }

    fun add(event: String, pictures: List<Uri>, isTicket: Boolean) {
        if (event.isBlank() || pictures.isEmpty()) return
        change {
            var anyFailed = false
            pictures.forEach { uri ->
                try {
                    add(event, DiaryPhoto.copyOf(context, uri), isTicket)
                } catch (e: IOException) {
                    Timber.w(e, "The picture could not be added")
                    anyFailed = true
                } catch (e: SecurityException) {
                    Timber.w(e, "The picture could not be read")
                    anyFailed = true
                }
            }
            if (anyFailed) failed.postValue(true)
        }
    }

    fun change(block: Diary.() -> Unit) = viewModelScope.launch(Dispatchers.IO) {
        try {
            diary.block()
        } catch (e: IOException) {
            Timber.w(e, "The diary could not be changed")
            failed.postValue(true)
        } catch (e: SecurityException) {
            Timber.w(e, "The diary could not be accessed")
            failed.postValue(true)
        }
    }

    private fun validated(event: DiaryEvent): DiaryEvent? {
        val title = event.title?.trim()?.ifEmpty { null }
        val artist = event.artist?.trim()?.ifEmpty { null }
        if (title == null && artist == null) return null
        val date = event.date?.trim()?.ifEmpty { null }
        val endDate = event.endDate?.trim()?.ifEmpty { null }
        if (date != null && DiaryEvent.shown(date) == null) return null
        if (endDate != null && DiaryEvent.shown(endDate) == null) return null
        val orderedEnd = if (date != null && endDate != null &&
            endDate < date.take(endDate.length)
        ) {
            date
        } else {
            endDate
        }
        return event.copy(
            kind = event.kind.trim().ifEmpty { DiaryEvent.CONCERT },
            title = title,
            artist = artist,
            date = date,
            endDate = orderedEnd,
            venue = event.venue?.trim()?.ifEmpty { null },
            city = event.city?.trim()?.ifEmpty { null },
            seat = event.seat?.trim()?.ifEmpty { null },
            price = event.price?.trim()?.ifEmpty { null },
            with = event.with?.trim()?.ifEmpty { null },
            rating = event.rating?.takeIf { it in 1..MAX_RATING },
            notes = event.notes?.trim()?.ifEmpty { null }
        )
    }

    companion object {
        private const val YEAR = 4
        private const val MAX_RATING = 10
        val KINDS = linkedMapOf(
            "concert" to R.string.diary_concert,
            "festival" to R.string.diary_festival,
            "show" to R.string.diary_show,
            "sport" to R.string.diary_sport,
            "other" to R.string.diary_other
        )
    }
}
