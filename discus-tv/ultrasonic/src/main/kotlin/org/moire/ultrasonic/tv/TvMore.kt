/*
 * TvMore.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.core.view.updateLayoutParams
import androidx.lifecycle.Observer
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import java.time.LocalDate
import java.time.ZoneId
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.getKoin
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.PodcastsChannel
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.model.ArtistAbout
import org.moire.ultrasonic.model.ArtistAboutModel
import org.moire.ultrasonic.service.AutoDj
import org.moire.ultrasonic.service.AutoDjConfig
import org.moire.ultrasonic.service.AutoDjRequest
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.service.YearInMusic
import org.moire.ultrasonic.service.YearTop
import org.moire.ultrasonic.service.toTrack
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.toTrack

/** An artist: their most played songs, their albums, and who sounds like them. */
class TvArtist(host: TvActivity, private val artist: ArtistOrIndex) : TvScreen(host) {
    override val view = inflate(R.layout.tv_home)
    private val note: TextView = view.findViewById(R.id.tv_note)
    private var top: List<Track> = emptyList()

    override fun start() {
        val shelves = view.findViewById<ViewGroup>(R.id.tv_shelves)
        (view.findViewById<View>(R.id.tv_page_title) as TextView).text = artist.name
        val shuffle = view.findViewById<TextView>(R.id.tv_shuffle_all)
        shuffle.setText(R.string.tv_shuffle)
        val mix = view.findViewById<TextView>(R.id.tv_playing)
        mix.setText(R.string.tv_artist_mix)

        val showSongs = songShelf(shelves, R.string.tv_top_songs) { top }
        val albumList = TvList<MusicDirectory.Child>(R.layout.tv_card) { card, album, _ ->
            albumCard(card, album)
        }
        val showAlbums = shelf(shelves, R.string.tv_albums, albumList)
        val showAlike = shelf(
            shelves,
            R.string.tv_artists_alike,
            TvList<Alike>(R.layout.tv_card) { row, alike, _ ->
                card(row, alike.name, null, cover(alike.song)) { open(alike) }
            }
        )
        val about = host.layoutInflater.inflate(R.layout.tv_shelf_card, shelves, false)
        about.updateLayoutParams<ViewGroup.MarginLayoutParams> {
            marginStart = host.resources.getDimensionPixelSize(R.dimen.tv_gap)
            marginEnd = host.resources.getDimensionPixelSize(R.dimen.tv_side)
        }
        about.isVisible = false
        shelves.addView(about)
        load(note) {
            val albums = host.library.albumsOf(artist)
            tell(about, albums.mapNotNull { it.title ?: it.album })
            showAlbums(albums.filterNot { it is Track && !it.isDirectory })
            if (albums.isEmpty()) note.setText(R.string.tv_empty_list)
            shuffle.setOnClickListener {
                host.fetch({ host.library.songsIn(albums) }) { play(it, shuffle = true) }
            }
            focusOn(shuffle)
            // Not every server can tell these: the page is whole without them.
            top = host.library.topSongs(artist.name)
            showSongs(top)
            val similar = host.library.similarTo(artist.id)
            mix.setOnClickListener { play((top + similar).shuffled()) }
            showAlike(alike(similar))
        }
    }

    /** Who they are, from MusicBrainz and Wikipedia, once that is turned on. */
    private fun tell(row: View, titles: List<String>) {
        val model = host.getKoin().get<ArtistAboutModel>()
        val watch = Observer<ArtistAbout?> { said ->
            row.isVisible = said != null
            if (said == null) return@Observer
            val name = if (said.isOn) R.string.artist_about else R.string.artist_offer
            row.findViewById<TextView>(R.id.tv_shelf_item_title).text = text(name)
            row.findViewById<TextView>(R.id.tv_shelf_item_subtitle).text = if (said.isOn) {
                val missing = said.missing.takeIf { it.isNotEmpty() }?.joinToString { it.title }
                    ?.let { "${text(R.string.artist_missing_title)}: $it" }
                val others = said.others.takeIf { it.isNotEmpty() }?.joinToString()
                    ?.let { host.getString(R.string.artist_similar_others, it) }
                listOfNotNull(
                    said.who.ifBlank {
                        null
                    },
                    said.bio?.text,
                    missing,
                    others,
                    said.note?.let(::text)
                )
                    .joinToString("\n\n")
            } else {
                text(R.string.artist_offer_text)
            }
            row.setOnClickListener {
                if (!said.isOn) {
                    model.turnOn()
                } else if (said.failed) {
                    model.load()
                }
            }
        }
        row.findViewById<View>(R.id.tv_shelf_item_lending).isVisible = false
        row.findViewById<View>(R.id.tv_shelf_item_status).isVisible = false
        model.about.observeForever(watch)
        scope.coroutineContext.job.invokeOnCompletion { model.about.removeObserver(watch) }
        model.show(artist.name, titles)
    }

    private class Alike(val id: String, val name: String, val song: Track)

    private fun alike(songs: List<Track>) = songs
        .filter {
            !it.artistId.isNullOrEmpty() && !it.artist.isNullOrBlank() &&
                it.artistId != artist.id
        }
        .distinctBy { it.artistId }
        .map { Alike(it.artistId!!, it.artist!!, it) }

    private fun open(alike: Alike) = host.fetch({ host.library.artists() }) { all ->
        val found = all.firstOrNull { it.id == alike.id }
        if (found == null) say(R.string.tv_nothing_found) else open(found)
    }
}

/** Songs under one another in a shelf. */
private fun TvScreen.songShelf(
    parent: ViewGroup,
    title: Int,
    songs: () -> List<Track>
): (List<Track>) -> Unit {
    val show = shelf(parent, title, songList(songs = songs))
    parent.getChildAt(parent.childCount - 1).findViewById<RecyclerView>(R.id.tv_shelf_list)
        .layoutManager = LinearLayoutManager(host)
    return show
}

/** A year of listening: how much, and what most. */
class TvYear(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_home)
    private val shelves: ViewGroup = view.findViewById(R.id.tv_shelves)
    private val note: TextView = view.findViewById(R.id.tv_note)
    private val title: TextView = view.findViewById(R.id.tv_page_title)
    private val years: TextView = view.findViewById(R.id.tv_shuffle_all)
    private val playAll: TextView = view.findViewById(R.id.tv_playing)
    private val zone = ZoneId.systemDefault()
    private var plays: List<PlayRow> = emptyList()

    override fun start() {
        title.setText(R.string.tv_year_title)
        years.setText(R.string.tv_year_choose)
        playAll.setText(R.string.tv_play)
        load(note) {
            host.history.shared.refresh()
            plays = host.history.since(0).first()
            val known = YearInMusic.years(plays, zone).sortedDescending()
            if (known.isEmpty()) {
                note.setText(R.string.tv_year_empty)
                years.isVisible = false
                playAll.isVisible = false
                return@load
            }
            years.setOnClickListener {
                menu(text(R.string.tv_year_title), known.map { year -> "$year" to { fill(year) } })
            }
            fill(known.first())
            focusOn(years)
        }
    }

    private fun fill(year: Int) = scope.launch {
        val found = withContext(Dispatchers.Default) {
            YearInMusic.of(plays, year, LocalDate.now(zone), zone)
        } ?: return@launch
        shelves.removeAllViews()
        title.text = host.getString(R.string.tv_year_of, year)
        note.isVisible = true
        note.text = host.getString(
            R.string.tv_year_sum,
            found.plays,
            TimeUnit.MILLISECONDS.toHours(found.playedMs),
            found.artists,
            found.days
        )
        val songs = found.topSongs.map { it.play.toTrack() }
        playAll.setOnClickListener { play(songs, at = 0) }
        val named = TvList<YearTop>(R.layout.tv_shelf_card) { row, top, at ->
            line(
                row,
                "${at + 1}.  ${top.play.title.orEmpty()}",
                SongText.artists(top.play.artist),
                top
            )
            row.setOnClickListener { play(songs, at = at) }
        }
        lines(R.string.tv_top_songs, named, found.topSongs)
        val artists = TvList<YearTop>(R.layout.tv_shelf_card) { row, top, at ->
            line(row, "${at + 1}.  ${top.artist.orEmpty()}", null, top)
        }
        lines(R.string.tv_artists, artists, found.topArtists)
        val albums = TvList<YearTop>(R.layout.tv_shelf_card) { row, top, at ->
            line(row, "${at + 1}.  ${top.play.album.orEmpty()}", SongText.artists(top.artist), top)
        }
        lines(R.string.tv_albums, albums, found.topAlbums)
    }

    private fun lines(title: Int, list: TvList<YearTop>, found: List<YearTop>) {
        val show = shelf(shelves, title, list)
        shelves.getChildAt(shelves.childCount - 1).findViewById<RecyclerView>(R.id.tv_shelf_list)
            .layoutManager = LinearLayoutManager(host)
        show(found)
    }

    private fun line(row: View, name: String, under: String?, top: YearTop) {
        row.findViewById<TextView>(R.id.tv_shelf_item_title).text = name
        row.findViewById<TextView>(R.id.tv_shelf_item_subtitle).apply {
            text = under
            isVisible = !under.isNullOrBlank()
        }
        row.findViewById<View>(R.id.tv_shelf_item_lending).isVisible = false
        row.findViewById<TextView>(R.id.tv_shelf_item_status).apply {
            isVisible = true
            text = host.resources.getQuantityString(R.plurals.tv_plays, top.plays, top.plays)
        }
        row.setOnClickListener(null)
    }
}

/** The podcasts the server follows; each opens its episodes. */
class TvPodcasts(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_grid)

    override fun start() {
        view.findViewById<TextView>(R.id.tv_title).setText(R.string.tv_podcasts)
        val note = view.findViewById<TextView>(R.id.tv_note)
        val items = view.findViewById<RecyclerView>(R.id.tv_items)
        val list = TvList<PodcastsChannel>(R.layout.tv_shelf_card) { row, channel, _ ->
            row.findViewById<TextView>(R.id.tv_shelf_item_title).text = channel.title
            row.findViewById<TextView>(R.id.tv_shelf_item_subtitle).apply {
                text = channel.description
                maxLines = 2
                isVisible = !channel.description.isNullOrBlank()
            }
            row.setOnClickListener {
                host.push(
                    TvEntry(host, channel.title.orEmpty(), null) {
                        host.library.episodesOf(channel)
                    }
                )
            }
        }
        items.layoutManager = LinearLayoutManager(host)
        items.adapter = list
        load(note) {
            val found = host.library.podcasts()
            list.show(found)
            if (found.isEmpty()) note.setText(R.string.tv_podcasts_empty) else focusOn(items)
        }
    }
}

/** A queue that goes with the song playing now, by the phone's own rules. */
fun TvScreen.autoDj() {
    val energies = listOf(
        R.string.tv_dj_any to null,
        R.string.tv_dj_chill to DJ_CHILL,
        R.string.tv_dj_balanced to DJ_BALANCED,
        R.string.tv_dj_high to DJ_HIGH
    )
    menu(
        text(R.string.tv_dj_energy),
        energies.map { (label, energy) ->
            text(label) to {
                menu(
                    text(R.string.tv_dj_length),
                    DJ_SIZES.map { size ->
                        host.resources.getQuantityString(R.plurals.tv_songs_count, size, size) to {
                            startDj(energy, size)
                        }
                    }
                )
            }
        }
    )
}

private fun TvScreen.startDj(energy: Double?, size: Int) {
    val now = host.playback.snapshot.value
    val song = now.currentMediaItem?.toTrack()
    val queued = now.queueInPlayOrder.mapTo(HashSet()) { it.mediaItem.mediaId }
    host.fetch({
        withContext(Dispatchers.IO) {
            val pool = host.allSongs.load()
            val seeds = song?.let(::listOf)
                ?: pool.filter {
                    it.starred
                }.shuffled().take(DJ_SEEDS).ifEmpty { pool.shuffled().take(1) }
            val config = AutoDjConfig(size = size, targetEnergy = energy)
            AutoDj.generate(
                AutoDjRequest(
                    seeds,
                    pool,
                    recentIds = queued,
                    nowMs = System.currentTimeMillis(),
                    config = config
                )
            ).tracks
        }
    }) { songs ->
        when {
            songs.isEmpty() -> say(R.string.tv_nothing_to_play)

            song == null -> play(songs, at = 0)

            else -> {
                queueSongs(songs, QueueInsertionMode.AFTER_CURRENT)
                host.showPlayer()
            }
        }
    }
}

/** Takes any album off the shelf and shows it. */
fun TvScreen.spinTonight() = host.fetch({ host.library.allAlbums() }) { albums ->
    val album = albums.randomOrNull()
    if (album == null) say(R.string.tv_nothing_to_play) else openAlbum(album, null)
}

private const val DJ_CHILL = 0.25
private const val DJ_BALANCED = 0.55
private const val DJ_HIGH = 0.85
private const val DJ_SEEDS = 3
private val DJ_SIZES = listOf(15, 30, 50)
