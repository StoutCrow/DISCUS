/*
 * TvBrowse.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.content.res.ColorStateList
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.ImageView
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.recyclerview.widget.GridLayoutManager
import androidx.recyclerview.widget.RecyclerView
import java.util.Locale
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.Mix
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.util.ReleaseLabels
import org.moire.ultrasonic.util.SongText
import timber.log.Timber

private const val SHELF = 20
private const val ICON_EDGE = 4

/** Asks the server; a failure says so on the screen instead of closing the app. */
@Suppress("TooGenericExceptionCaught")
fun TvScreen.load(note: TextView, block: suspend () -> Unit): Job = scope.launch {
    note.setText(R.string.tv_loading)
    note.isVisible = true
    try {
        block()
        if (note.text == host.getString(R.string.tv_loading)) note.isVisible = false
    } catch (cancelled: CancellationException) {
        throw cancelled
    } catch (e: Exception) {
        Timber.w(e, "The TV screen could not load")
        note.text = host.errors.getErrorMessage(e)
    }
}

fun TvScreen.cover(entry: MusicDirectory.Child): (ImageView) -> Unit = { view ->
    host.images.executeOn { it.loadImage(view, entry, false, coverPx) }
}

fun TvScreen.albumCard(view: View, album: MusicDirectory.Child) {
    card(
        view,
        album.title ?: album.album ?: album.name,
        SongText.artists(album.artist),
        cover(album)
    ) { openAlbum(album, view.findViewById(R.id.tv_card_cover)) }
    val releaseBadge = view.findViewById<TextView>(R.id.tv_release_badge)
    val badge = ReleaseLabels.of(album).text
    releaseBadge?.text = badge
    releaseBadge?.isVisible = badge != null
    view.setOnLongClickListener {
        albumMenu(album)
        true
    }
}

/** An album's page; [from] is the cover that was chosen, which grows into the page's. */
fun TvScreen.openAlbum(entry: MusicDirectory.Child, from: ImageView?) {
    // A folder may hold more folders, which the album page cannot show.
    if (!host.library.byTags) {
        val title = entry.title ?: entry.album ?: entry.name.orEmpty()
        return host.push(TvEntry(host, title, cover(entry)) { host.library.contentsOf(entry) })
    }
    val page = TvAlbum(host, entry)
    val start = from?.let(TvMotion::place)
    host.push(page)
    if (from != null && start != null) host.grow(from, start, page.art)
}

fun TvScreen.open(playlist: Playlist) = host.push(TvPlaylist(host, playlist))

fun TvScreen.open(artist: ArtistOrIndex) = host.push(
    if (host.library.byTags) {
        TvArtist(host, artist)
    } else {
        TvEntry(host, artist.name.orEmpty(), null) { host.library.albumsOf(artist) }
    }
)

/** Plays [tracks] from [at] and shows the player. */
fun TvScreen.play(tracks: List<Track>, at: Int? = null, shuffle: Boolean = false) {
    if (tracks.isEmpty()) return say(R.string.tv_nothing_to_play)
    val ordered = if (!shuffle) TvStyleSettings.preferredAlbumOrder(tracks) else tracks
    val startAt = if (!shuffle && at != null && at in tracks.indices && ordered !== tracks) {
        ordered.indexOf(tracks[at]).coerceAtLeast(0)
    } else {
        at
    }
    // The host's scope: the player screen goes over this one and the queue fills on.
    scope.launch {
        if (!shuffle && TvStyleSettings.artistIntent) {
            host.playback.setShuffleModeEnabled(false)
        }
        if (startAt == null) {
            host.queue.add(ordered, QueueInsertionMode.CLEAR, autoPlay = true, shuffle = shuffle)
        } else {
            host.queue.add(ordered, QueueInsertionMode.CLEAR, autoPlay = true, startIndex = startAt)
        }
        host.showPlayer()
    }
}

/** Other ways to start music, beside the mixes. */
private enum class Way(val title: Int, val icon: Int, val open: TvScreen.() -> Unit) {
    AUTO_DJ(R.string.tv_dj, R.drawable.ic_sheet_mix, { autoDj() }),
    SPIN(R.string.tv_spin_tonight, R.drawable.ic_library_album, { spinTonight() }),
    YEAR(R.string.tv_year_title, R.drawable.ic_history, { host.push(TvYear(host)) }),
    PODCASTS(R.string.tv_podcasts, R.drawable.ic_menu_podcasts, { host.push(TvPodcasts(host)) })
}

/** The first screen: what was played and added lately, and the mixes. */
class TvHome(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_home)
    override val place = TvPlace.HOME
    private val note: TextView = view.findViewById(R.id.tv_note)

    override fun start() {
        val shuffle = view.findViewById<View>(R.id.tv_shuffle_all)
        shuffle.setOnClickListener {
            load(note) { play(withContext(Dispatchers.IO) { host.radio.everything() }) }
        }
        view.findViewById<View>(R.id.tv_playing).setOnClickListener { host.showPlayer() }
        focusOn(shuffle)
        fill()
    }

    private fun fill() {
        val shelves = view.findViewById<ViewGroup>(R.id.tv_shelves)
        fun albums(title: Int, type: AlbumListType) = type to shelf(
            shelves,
            title,
            TvList<Album>(R.layout.tv_card) { card, album, _ -> albumCard(card, album) }
        )
        val first = listOf(
            albums(R.string.tv_recently_played, AlbumListType.RECENT),
            albums(R.string.tv_recently_added, AlbumListType.NEWEST)
        )
        shelf(
            shelves,
            R.string.mix_title,
            TvList<Mix>(R.layout.tv_card) { row, mix, _ ->
                card(row, text(mix.title), null, icon(mix.icon)) { open(mix) }
            }
        ).invoke(Mix.entries)
        shelf(
            shelves,
            R.string.tv_more_ways,
            TvList<Way>(R.layout.tv_card) { row, way, _ ->
                card(row, text(way.title), null, icon(way.icon)) { way.open(this) }
            }
        ).invoke(Way.entries)
        val lists = first + listOf(
            albums(R.string.tv_most_played, AlbumListType.FREQUENT),
            albums(R.string.tv_random, AlbumListType.RANDOM)
        )
        load(note) {
            var any = false
            lists.forEach { (type, show) ->
                val found = host.albums.load(type, SHELF)
                any = any || found.isNotEmpty()
                show(found)
            }
            if (!any) note.setText(R.string.tv_empty)
        }
    }

    private fun icon(drawable: Int): (ImageView) -> Unit = { view ->
        view.setBackgroundColor(host.getColor(R.color.tv_button))
        view.scaleType = ImageView.ScaleType.CENTER_INSIDE
        val pad = coverPx / ICON_EDGE
        view.setPadding(pad, pad, pad, pad)
        view.setImageResource(drawable)
        view.imageTintList = ColorStateList.valueOf(host.getColor(R.color.tv_text))
    }

    private fun open(mix: Mix) = host.push(
        TvEntry(host, text(mix.title), null, mix.empty) {
            withContext(Dispatchers.IO) { host.mixes.load(mix, fresh = false) }
        }
    )
}

/** An artist, album, folder or playlist: its albums as cards, its songs as a list. */
class TvEntry(
    host: TvActivity,
    private val title: String,
    private val art: ((ImageView) -> Unit)?,
    private val empty: Int = R.string.tv_empty_list,
    private val fetch: suspend () -> List<MusicDirectory.Child>
) : TvScreen(host) {
    override val view = inflate(R.layout.tv_grid)
    private var releaseFilter = ReleaseFilter.ALL
    private var allEntries: List<MusicDirectory.Child> = emptyList()

    override fun start() {
        view.findViewById<TextView>(R.id.tv_title).text = title
        val items = view.findViewById<RecyclerView>(R.id.tv_items)
        val note = view.findViewById<TextView>(R.id.tv_note)
        load(note) {
            val all = fetch()
            val songs = all.filterIsInstance<Track>().filterNot { it.isDirectory }
            if (all.isEmpty()) {
                note.setText(empty)
            } else if (songs.size == all.size) {
                showSongs(items, songs)
            } else {
                allEntries = all
                showReleaseFilters(items, note)
                showFolders(items, note, filteredEntries())
                focusOn(items)
            }
        }
    }

    private fun filteredEntries(): List<MusicDirectory.Child> = allEntries.filter { entry ->
        if (entry is Track && !entry.isDirectory) {
            true
        } else {
            releaseFilter.matches(ReleaseLabels.of(entry).kind)
        }
    }

    private fun showReleaseFilters(items: RecyclerView, note: TextView) {
        val bar = view.findViewById<View>(R.id.tv_filters_bar) ?: return
        val group = view.findViewById<ViewGroup>(R.id.tv_filters) ?: return
        val hasAlbums = allEntries.any { it is Album || it.isDirectory }
        bar.isVisible = hasAlbums
        if (!hasAlbums) return
        val had = group.findFocus()?.tag
        group.removeAllViews()
        ReleaseFilter.entries.forEach { filter ->
            val chip = host.layoutInflater.inflate(R.layout.tv_tab, group, false) as TextView
            chip.setText(filter.labelRes)
            chip.isActivated = filter == releaseFilter
            chip.tag = filter
            chip.setOnClickListener {
                releaseFilter = filter
                showReleaseFilters(items, note)
                showFolders(items, note, filteredEntries())
            }
            group.addView(chip)
            if (had == filter) chip.post { chip.requestFocus() }
        }
    }

    private fun showFolders(
        items: RecyclerView,
        note: TextView,
        shown: List<MusicDirectory.Child>
    ) {
        val list = TvList<MusicDirectory.Child>(R.layout.tv_card) { row, entry, _ ->
            if (entry is Track && !entry.isDirectory) {
                card(row, entry.title, SongText.artists(entry.artist), cover(entry)) {
                    play(listOf(entry))
                }
            } else {
                albumCard(row, entry)
            }
        }
        items.layoutManager = GridLayoutManager(host, host.columns)
        items.adapter = list
        list.show(shown)
        note.setText(empty)
        note.isVisible = shown.isEmpty()
    }

    private fun showSongs(items: RecyclerView, songs: List<Track>) {
        val actions = view.findViewById<View>(R.id.tv_actions)
        actions.isVisible = true
        val playAll = view.findViewById<View>(R.id.tv_play_all)
        playAll.setOnClickListener { play(songs, at = 0) }
        view.findViewById<View>(R.id.tv_shuffle).setOnClickListener { play(songs, shuffle = true) }
        view.findViewById<View>(R.id.tv_download).setOnClickListener { download(songs) }
        art?.let { load ->
            view.findViewById<ImageView>(R.id.tv_cover).also { it.isVisible = true }.let(load)
        }
        val list = songList { songs }
        items.layoutManager = androidx.recyclerview.widget.LinearLayoutManager(host)
        items.adapter = list
        list.show(songs)
        focusOn(playAll)
    }
}

/** Songs to pick from. OK plays from there on; holding OK offers to queue the song. */
fun TvScreen.songList(
    art: Boolean = true,
    menu: (Track, Int) -> Unit = { song, _ -> songMenu(song) },
    songs: () -> List<Track>
) =
    TvList<Track>(R.layout.tv_song) { row, song, position ->
        // A list from all over shows covers; an album's page numbers its songs instead.
        songArt(row, song.takeIf { art })
        row.findViewById<TextView>(R.id.tv_song_number).apply {
            isVisible = !art
            text = String.format(Locale.getDefault(), "%d", position + 1)
        }
        row.findViewById<TextView>(R.id.tv_song_title).text = song.title
        // On an album's page the page itself says what the release is.
        val labels = if (art) ReleaseLabels.of(song) else ReleaseLabels.versions(song.title)
        row.findViewById<TextView>(R.id.tv_song_artist).text =
            listOfNotNull(SongText.artists(song.artist), ReleaseLabels.text(labels))
                .filter { it.isNotBlank() }.joinToString(" \u00B7 ")
        row.findViewById<TextView>(R.id.tv_song_time).text = clock((song.duration ?: 0) * MS)
        row.setOnClickListener { play(songs(), at = position) }
        row.setOnLongClickListener {
            menu(song, position)
            true
        }
    }

class TvSearch(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_search)
    override val place = TvPlace.SEARCH
    private var running: Job? = null

    override fun start() {
        val field = view.findViewById<EditText>(R.id.tv_query)
        val note = view.findViewById<TextView>(R.id.tv_note)
        val shelves = view.findViewById<ViewGroup>(R.id.tv_shelves)
        val artists = shelf(
            shelves,
            R.string.tv_artists,
            TvList<ArtistOrIndex>(R.layout.tv_card) { row, artist, _ ->
                card(row, artist.name, null, null) { open(artist) }
            }
        )
        val albums = shelf(
            shelves,
            R.string.tv_albums,
            TvList<Album>(R.layout.tv_card) { row, album, _ -> albumCard(row, album) }
        )
        var found: List<Track> = emptyList()
        val showSongs = shelf(shelves, R.string.tv_songs, songList { found })
        shelves.getChildAt(shelves.childCount - 1)
            .findViewById<RecyclerView>(R.id.tv_shelf_list).layoutManager =
            androidx.recyclerview.widget.LinearLayoutManager(host)
        field.setOnEditorActionListener { _, action, _ ->
            val query = field.text.toString().trim()
            if (action == EditorInfo.IME_ACTION_SEARCH && query.isNotEmpty()) {
                running?.cancel()
                running = load(note) {
                    val result = host.library.search(query)
                    found = result.songs
                    artists(result.artists)
                    albums(result.albums)
                    showSongs(found)
                    if (found.isEmpty() && result.albums.isEmpty() && result.artists.isEmpty()) {
                        note.setText(R.string.tv_nothing_found)
                    }
                }
            }
            false
        }
        focusOn(field)
    }
}

/** The small cover at the start of a song's row; none hides its place. */
fun TvScreen.songArt(row: View, song: Track?) {
    val image = row.findViewById<ImageView>(R.id.tv_song_art)
    image.isVisible = song != null
    if (song != null) {
        host.images.executeOn { it.loadImage(image, song, false, coverPx) }
    } else {
        image.setImageDrawable(null)
    }
}

internal const val MS = 1000L
private const val MINUTE = 60

internal fun clock(ms: Long): String {
    val seconds = ms / MS
    return "%d:%02d".format(seconds / MINUTE, seconds % MINUTE)
}
