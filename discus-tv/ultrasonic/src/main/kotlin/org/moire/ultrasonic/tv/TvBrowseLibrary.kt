/*
 * TvBrowseLibrary.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup
import android.view.ViewOutlineProvider
import android.view.animation.DecelerateInterpolator
import android.widget.ImageView
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.recyclerview.widget.GridLayoutManager
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import java.util.Locale
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.koin.java.KoinJavaComponent.get
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.domain.Genre
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.ReleaseLabels
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.toTrack
import org.moire.ultrasonic.view.analog.AnalogLook

/** The library's tabs, in the order every Discus uses; this TV adds what it has downloaded. */
private enum class Tab(val title: Int) {
    SONGS(R.string.main_songs_title),
    ALBUMS(R.string.main_albums_title),
    ARTISTS(R.string.main_artists_title),
    GENRES(R.string.main_genres_title),
    FAVORITES(R.string.main_songs_starred),
    RANDOM(R.string.main_songs_random),
    DOWNLOADS(R.string.menu_downloads),
    MUSIC_DISCS(R.string.tv_shelf_music_discs),
    MOVIES_TV(R.string.tv_shelf_movies_tv),
    GAMES(R.string.tv_shelf_games),
    BOOKS_COMICS(R.string.tv_shelf_books_comics),
    BOARD_GAMES(R.string.tv_shelf_board_games),
    DEVICES(R.string.tv_shelf_devices),
    YEAR_IN_MEDIA(R.string.tv_shelf_year_in_media);

    val shelfKind: TvShelfKind?
        get() = when (this) {
            MUSIC_DISCS -> TvShelfKind.MUSIC_DISCS
            MOVIES_TV -> TvShelfKind.MOVIES_TV
            GAMES -> TvShelfKind.GAMES
            BOOKS_COMICS -> TvShelfKind.BOOKS_COMICS
            BOARD_GAMES -> TvShelfKind.BOARD_GAMES
            DEVICES -> TvShelfKind.DEVICES
            else -> null
        }
}

class TvLibraryScreen(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_library)
    override val place = TvPlace.LIBRARY
    private val tabs: ViewGroup = view.findViewById(R.id.tv_tabs)
    private val items: RecyclerView = view.findViewById(R.id.tv_items)
    private val note: TextView = view.findViewById(R.id.tv_note)
    private var loading: Job? = null
    private var recentJob: Job? = null
    private val views: ViewGroup = view.findViewById(R.id.tv_views)
    private val filtersBar: View = view.findViewById(R.id.tv_filters_bar)
    private val filters: ViewGroup = view.findViewById(R.id.tv_filters)
    private val shelfSource by lazy { TvShelfSource(host) }
    private val shelfStore by lazy { TvShelfStore(host, shelfSource::items) }
    private var shelvesAsked = false
    private var currentTab = Tab.ALBUMS
    private var releaseFilter = ReleaseFilter.ALL
    private var progressFilter = ShelfProgressFilter.ALL
    private var found: List<Album> = emptyList()
    private var recentlyPlayedIds: Set<String> = emptySet()
    private var launching = false

    override fun onShow() {
        launching = false
    }

    override fun start() {
        items.itemAnimator = null
        Tab.entries.forEach { tab ->
            val button = host.layoutInflater.inflate(R.layout.tv_tab, tabs, false) as TextView
            button.setText(tab.title)
            button.setOnClickListener { open(tab) }
            tabs.addView(button)
        }
        focusOn(tabs.getChildAt(Tab.ALBUMS.ordinal))
        open(Tab.ALBUMS)
    }

    private fun open(tab: Tab) {
        currentTab = tab
        for (index in 0 until tabs.childCount) {
            tabs.getChildAt(index).isActivated = index == tab.ordinal
        }
        loading?.cancel()
        recentJob?.cancel()
        items.adapter = null
        note.isVisible = false
        showViews(tab == Tab.ALBUMS)
        showFilters()
        if (tab == Tab.ALBUMS) refreshRecentlyPlayed()
        loading = when {
            tab == Tab.DOWNLOADS -> showDownloads()

            tab.shelfKind != null -> {
                showNonMusicShelf(tab.shelfKind!!)
                null
            }

            tab == Tab.YEAR_IN_MEDIA -> {
                showYearInMedia()
                null
            }

            else -> load(note) { fill(tab) }
        }
    }

    private fun refreshRecentlyPlayed() {
        val playingAlbumId = host.playback.snapshot.value.currentMediaItem?.toTrack()?.albumId
        recentJob = scope.launch {
            val recent = runCatching {
                host.albums.load(AlbumListType.RECENT, 20).map { it.id }
            }.getOrDefault(emptyList())
            val updated = buildSet {
                addAll(recent)
                if (!playingAlbumId.isNullOrBlank()) add(playingAlbumId)
            }
            if (updated != recentlyPlayedIds) {
                recentlyPlayedIds = updated
                items.adapter?.notifyDataSetChanged()
            }
        }
    }

    private fun applyPulledBadge(target: View, album: Album) {
        val pulled = album.id in recentlyPlayedIds
        target.findViewById<View>(R.id.tv_card_badge)?.isVisible = pulled
        target.findViewById<View>(R.id.tv_spine_pulled)?.isVisible = pulled
    }

    private suspend fun fill(tab: Tab) {
        val library = host.library
        when (tab) {
            Tab.SONGS -> songs(withContext(Dispatchers.IO) { host.allSongs.load() })

            Tab.ALBUMS -> albums(library.allAlbums().also { found = it })

            Tab.ARTISTS -> artists(library.artists())

            Tab.GENRES -> genres(library.genres())

            Tab.FAVORITES -> songs(library.favorites(), R.string.tv_no_favorites)

            Tab.RANDOM -> songs(library.randomSongs(), R.string.empty_random)

            Tab.DOWNLOADS,
            Tab.MUSIC_DISCS,
            Tab.MOVIES_TV,
            Tab.GAMES,
            Tab.BOOKS_COMICS,
            Tab.BOARD_GAMES,
            Tab.DEVICES,
            Tab.YEAR_IN_MEDIA -> Unit
        }
    }

    private fun <T> grid(adapter: TvList<T>, content: List<T>, empty: Int) {
        items.layoutManager = GridLayoutManager(host, host.columns)
        items.adapter = adapter
        adapter.show(content)
        if (content.isEmpty()) note.setText(empty)
    }

    private fun songs(found: List<Track>, empty: Int = R.string.tv_empty) {
        items.layoutManager = LinearLayoutManager(host)
        val list = songList { found }
        items.adapter = list
        list.show(found)
        if (found.isEmpty()) note.setText(empty)
    }

    private fun albums(found: List<Album>) {
        if (AlbumsView.chosen == AlbumsView.DISCS) {
            view.setBackgroundColor(AlbumsView.mood.backdropColor)
        } else {
            view.setBackgroundColor(host.getColor(R.color.tv_page))
        }
        val visible = found.filter { releaseFilter.matches(ReleaseLabels.of(it).kind) }
        note.isVisible = visible.isEmpty()
        when (AlbumsView.chosen) {
            AlbumsView.COVERS -> grid(
                TvList<Album>(R.layout.tv_card) { card, album, _ ->
                    albumCard(card, album)
                    applyPulledBadge(card, album)
                },
                visible,
                R.string.tv_empty
            )

            AlbumsView.DISCS ->
                if (AlbumsView.spines) {
                    shelf(AlbumsView.kind, visible)
                } else {
                    grid(discs(AlbumsView.kind), visible, R.string.tv_empty)
                }

            AlbumsView.LIST -> {
                items.layoutManager = LinearLayoutManager(host)
                val list = albumRows()
                items.adapter = list
                list.show(visible)
                if (visible.isEmpty()) note.setText(R.string.tv_empty)
            }
        }
    }

    private fun discs(kind: AnalogLook) = TvList<Album>(R.layout.tv_disc_card) { card, album, _ ->
        val disc = card.findViewById<TvDisc>(R.id.tv_disc)
        disc.kind = kind
        disc.burned = kind == AnalogLook.CD && AlbumsView.isMixtape(album)
        disc.burnedLabel = album.title ?: album.album ?: album.name.orEmpty()
        albumCard(card, album)
        applyPulledBadge(card, album)
        card.setOnKeyListener { v, keyCode, event ->
            handleShelfPlayKey(v, keyCode, event, album, disc)
        }
    }

    private fun handleShelfPlayKey(
        target: View,
        keyCode: Int,
        event: KeyEvent,
        album: Album,
        disc: TvDisc?
    ): Boolean {
        if (event.action != KeyEvent.ACTION_DOWN || event.repeatCount != 0) return false
        if (keyCode != KeyEvent.KEYCODE_MEDIA_PLAY &&
            keyCode != KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE
        ) {
            return false
        }
        if (launching) return true
        launching = true
        host.fetch({ host.library.contentsOf(album) }) { entries ->
            val tracks = entries.filterIsInstance<Track>().filterNot { it.isDirectory }
            if (tracks.isEmpty()) {
                launching = false
                say(R.string.tv_nothing_to_play)
                return@fetch
            }
            disc?.peek = true
            TvMotion.flyOff(target) {
                launching = false
                disc?.peek = false
                play(tracks, at = 0)
            }
        }
        return true
    }

    /** As many spines across as fit, each the colour of its own cover. */
    private fun shelf(kind: AnalogLook, found: List<Album>) {
        val (width, height) = when (kind) {
            AnalogLook.VINYL -> R.dimen.tv_spine_record to R.dimen.tv_spine_record_height
            AnalogLook.CD -> R.dimen.tv_spine_cd to R.dimen.tv_spine_cd_height
            AnalogLook.CASSETTE -> R.dimen.tv_spine_tape to R.dimen.tv_spine_tape_height
        }
        val wide = host.resources.getDimensionPixelSize(width)
        val tall = host.resources.getDimensionPixelSize(height)
        val density = host.resources.displayMetrics.density
        val list = TvList<Album>(R.layout.tv_spine) { spine, album, _ ->
            spine.layoutParams.width = wide
            spine.layoutParams.height = tall
            spine.outlineProvider = ViewOutlineProvider.BOUNDS
            spine.elevation = 2f * density
            val art = spine.findViewById<ImageView>(R.id.tv_spine_art)
            cover(album)(art)
            val name = album.title ?: album.album ?: album.name
            val releaseTag = ReleaseLabels.of(album).text?.let { "[$it]" }
            val by = SongText.artists(album.artist)
            val label = spine.findViewById<TextView>(R.id.tv_spine_name)
            label.text =
                listOfNotNull(name, releaseTag, by).filter {
                    it.isNotBlank()
                }.joinToString(" \u00B7 ")
            label.layoutParams.width = tall
            label.layoutParams.height = wide
            spine.contentDescription = label.text
            applyPulledBadge(spine, album)
            spine.setOnFocusChangeListener { v, hasFocus ->
                v.animate().cancel()
                v.setLayerType(View.LAYER_TYPE_HARDWARE, null)
                v.animate()
                    .scaleX(if (hasFocus) 1.12f else 1f)
                    .scaleY(if (hasFocus) 1.12f else 1f)
                    .translationY(if (hasFocus) -10f * density else 0f)
                    .translationZ(if (hasFocus) 12f * density else 0f)
                    .setDuration(if (hasFocus) 220L else 200L)
                    .setInterpolator(DecelerateInterpolator(2f))
                    .withEndAction { v.setLayerType(View.LAYER_TYPE_NONE, null) }
                    .start()
            }
            spine.setOnClickListener { openAlbum(album, art) }
            spine.setOnLongClickListener {
                albumMenu(album)
                true
            }
            spine.setOnKeyListener { v, keyCode, event ->
                handleShelfPlayKey(v, keyCode, event, album, null)
            }
        }
        items.post {
            val space = items.width - items.paddingStart - items.paddingEnd
            val margin = host.resources.getDimensionPixelSize(R.dimen.tv_spine_gap)
            items.layoutManager =
                GridLayoutManager(host, (space / (wide + margin)).coerceAtLeast(1))
            items.adapter = list
            list.show(found)
        }
        if (found.isEmpty()) note.setText(R.string.tv_empty)
    }

    private fun albumRows() = TvList<Album>(R.layout.tv_song) { row, album, _ ->
        val art = row.findViewById<ImageView>(R.id.tv_song_art)
        art.isVisible = true
        cover(album)(art)
        val release = ReleaseLabels.of(album).text
        val yearText = SongText.year(album.year)?.toString()
        fill(
            row,
            null,
            album.title ?: album.album ?: album.name,
            SongText.artists(album.artist),
            listOfNotNull(release, yearText).joinToString(PageHeader.SEPARATOR)
        )
        row.setOnClickListener { openAlbum(album, art) }
        row.setOnLongClickListener {
            albumMenu(album)
            true
        }
    }

    private fun showFilters() {
        val showRelease = currentTab == Tab.ALBUMS
        val showProgress = currentTab.shelfKind?.supportsProgress == true
        filtersBar.isVisible = showRelease || showProgress
        if (!filtersBar.isVisible) return
        val had = filters.findFocus()?.tag
        filters.removeAllViews()
        if (showRelease) {
            ReleaseFilter.entries.forEach { filter ->
                val chip = host.layoutInflater.inflate(R.layout.tv_tab, filters, false) as TextView
                chip.setText(filter.labelRes)
                chip.isActivated = filter == releaseFilter
                chip.tag = filter
                chip.setOnClickListener {
                    releaseFilter = filter
                    showFilters()
                    albums(found)
                }
                filters.addView(chip)
                if (had == filter) chip.post { chip.requestFocus() }
            }
        } else {
            ShelfProgressFilter.entries.forEach { filter ->
                val chip = host.layoutInflater.inflate(R.layout.tv_tab, filters, false) as TextView
                chip.setText(filter.labelRes)
                chip.isActivated = filter == progressFilter
                chip.tag = filter
                chip.setOnClickListener {
                    progressFilter = filter
                    showFilters()
                    currentTab.shelfKind?.let(::showNonMusicShelf)
                }
                filters.addView(chip)
                if (had == filter) chip.post { chip.requestFocus() }
            }
        }
    }

    private fun showNonMusicShelf(kind: TvShelfKind) {
        view.setBackgroundColor(host.getColor(R.color.tv_page))
        askForShelves()
        val entries = shelfStore.itemsFor(kind, progressFilter)
        items.layoutManager = LinearLayoutManager(host)
        val adapter = TvList<TvShelfItem>(R.layout.tv_shelf_card) { card, item, _ ->
            card.findViewById<TextView>(R.id.tv_shelf_item_title).text = item.title
            card.findViewById<TextView>(R.id.tv_shelf_item_subtitle).text = item.cardSubtitle()
            val lent = item.lendingBadge()
            card.findViewById<TextView>(R.id.tv_shelf_item_lending).apply {
                text = lent
                isVisible = lent != null
            }
            card.findViewById<TextView>(R.id.tv_shelf_item_status).apply {
                isVisible = item.kind.supportsProgress
                text = item.progress.label
            }
            card.setOnClickListener {
                host.push(
                    TvShelfSheet(host, item, shelfStore) {
                        if (currentTab.shelfKind == kind) showNonMusicShelf(kind)
                    }
                )
            }
            if (item.kind.supportsProgress) {
                card.setOnLongClickListener {
                    menu(
                        item.title,
                        ShelfProgress.entries.map { status ->
                            status.label to {
                                shelfStore.setProgress(item.id, status)
                                showNonMusicShelf(kind)
                            }
                        }
                    )
                    true
                }
            } else {
                card.setOnLongClickListener(null)
            }
        }
        items.adapter = adapter
        adapter.show(entries)
        note.setText(
            if (progressFilter ==
                ShelfProgressFilter.ALL
            ) {
                R.string.tv_shelf_empty
            } else {
                R.string.tv_empty_list
            }
        )
        note.isVisible = entries.isEmpty()
    }

    /** Once for each visit to the library; the shelf on show is redrawn when it changed. */
    private fun askForShelves() {
        if (shelvesAsked) return
        shelvesAsked = true
        scope.launch {
            val changed = withContext(Dispatchers.IO) {
                shelfSource.refresh(get<ActiveServerProvider>(ActiveServerProvider::class.java).getActiveServer())
            }
            if (changed) {
                currentTab.shelfKind?.let(::showNonMusicShelf)
                if (currentTab == Tab.YEAR_IN_MEDIA) showYearInMedia()
            }
        }
    }

    private fun showYearInMedia() {
        view.setBackgroundColor(host.getColor(R.color.tv_page))
        askForShelves()
        val stats = shelfStore.yearInMedia()
        items.layoutManager = LinearLayoutManager(host)
        val lines = stats.summaryLines()
        val adapter = TvList<String>(R.layout.tv_shelf_card) { card, line, index ->
            card.findViewById<TextView>(R.id.tv_shelf_item_title).text = line
            card.findViewById<TextView>(R.id.tv_shelf_item_subtitle).text =
                if (index == 0) "${stats.totalItems} total shelf items" else ""
            card.findViewById<View>(R.id.tv_shelf_item_lending).isVisible = false
            card.findViewById<View>(R.id.tv_shelf_item_status).isVisible = false
            card.setOnClickListener(null)
            card.setOnLongClickListener(null)
        }
        items.adapter = adapter
        adapter.show(lines)
        note.isVisible = false
    }

    /** Covers, Discs or List, and in Discs which disc; shown with the albums only. */
    private fun showViews(shown: Boolean) {
        views.isVisible = shown
        if (!shown) return
        val had = views.findFocus()?.tag
        views.removeAllViews()
        fun choice(label: Int, on: Boolean, pick: () -> Unit) {
            val button = host.layoutInflater.inflate(R.layout.tv_tab, views, false) as TextView
            button.setText(label)
            button.isActivated = on
            button.tag = label
            button.setOnClickListener {
                pick()
                showViews(true)
                albums(found)
            }
            views.addView(button)
            if (had == label) button.post { button.requestFocus() }
        }
        AlbumsView.entries.forEach {
            choice(it.label, it == AlbumsView.chosen) { AlbumsView.chosen = it }
        }
        if (AlbumsView.chosen != AlbumsView.DISCS) return
        AnalogLook.entries.forEach {
            choice(AlbumsView.label(it), it == AlbumsView.kind) { AlbumsView.kind = it }
        }
        choice(R.string.tv_fronts, !AlbumsView.spines) { AlbumsView.spines = false }
        choice(R.string.tv_spines, AlbumsView.spines) { AlbumsView.spines = true }
        ShelfMood.entries.forEach {
            choice(it.label, it == AlbumsView.mood) { AlbumsView.mood = it }
        }
    }

    private fun artists(found: List<ArtistOrIndex>) = grid(
        TvList<ArtistOrIndex>(R.layout.tv_name) { row, artist, _ ->
            (row as TextView).text = artist.name
            row.setOnClickListener { open(artist) }
        },
        found,
        R.string.tv_empty
    )

    private fun genres(found: List<Genre>) = grid(
        TvList<Genre>(R.layout.tv_name) { row, genre, _ ->
            (row as TextView).text = genre.name
            row.setOnClickListener {
                host.push(
                    TvEntry(host, genre.name, null) { host.library.songsOfGenre(genre.name) }
                )
            }
        },
        found,
        R.string.tv_empty
    )

    /** Follows the downloads as they come in; the focus stays on the same row meanwhile. */
    private fun showDownloads(): Job? {
        note.visibility = View.GONE
        items.layoutManager = LinearLayoutManager(host)
        var rows: List<Identifiable> = emptyList()
        val list = TvList<Identifiable>(R.layout.tv_song, { it.id.hashCode().toLong() }) {
                row,
                item,
                _
            ->
            if (item is Section) section(row, item) else saved(row, item as Track, rows)
        }
        items.adapter = list
        return host.observeDownloads(scope) { found ->
            rows = found
            list.show(found)
            if (found.isEmpty()) note.setText(R.string.tv_no_downloads)
            note.visibility = if (found.isEmpty()) View.VISIBLE else View.GONE
        }
    }

    private fun section(row: View, section: Section) {
        val title = section.title.takeUnless { it == R.string.downloads_saved } ?: R.string.tv_saved
        songArt(row, null)
        row.findViewById<View>(R.id.tv_song_number).isVisible = false
        fill(row, null, text(title), section.details, text(section.action!!))
        row.setOnLongClickListener(null)
        row.setOnClickListener {
            when (section.title) {
                R.string.downloads_pending -> host.downloads.cancelAll()
                R.string.downloads_failed -> host.downloads.retryFailed()
                else -> play(host.downloadModel.saved.tracks, shuffle = true)
            }
        }
    }

    private fun saved(row: View, song: Track, rows: List<Identifiable>) {
        val state = host.downloads.getDownloadState(song).name.lowercase(Locale.ROOT)
        songArt(row, song)
        row.findViewById<View>(R.id.tv_song_number).isVisible = false
        fill(
            row,
            null,
            song.title,
            listOfNotNull(
                ReleaseLabels.text(ReleaseLabels.of(song)),
                SongText.artists(song.artist),
                state.takeIf {
                    it != "pinned" &&
                        it != "done"
                }
            )
                .joinToString(PageHeader.SEPARATOR),
            clock((song.duration ?: 0) * MS)
        )
        row.setOnClickListener {
            val songs = rows.filterIsInstance<Track>()
            play(songs, at = songs.indexOfFirst { it.id == song.id }.coerceAtLeast(0))
        }
        row.setOnLongClickListener {
            songMenu(song)
            true
        }
    }

    private fun fill(row: View, number: String?, title: String?, under: String?, end: String) {
        row.findViewById<TextView>(R.id.tv_song_number).apply {
            isVisible = number != null
            text = number
        }
        row.findViewById<TextView>(R.id.tv_song_title).text = title
        row.findViewById<TextView>(R.id.tv_song_artist).text = under
        row.findViewById<TextView>(R.id.tv_song_time).text = end
    }
}

/** All releases in the library matching a clicked human credit chip. */
class TvCreditReleases(host: TvActivity, private val credit: CreditEntry) : TvScreen(host) {
    override val view = inflate(R.layout.tv_grid)

    override fun start() {
        view.findViewById<TextView>(R.id.tv_title).text =
            host.getString(R.string.tv_credit_releases_title, credit.role.label, credit.name)
        val note = view.findViewById<TextView>(R.id.tv_note)
        val items = view.findViewById<RecyclerView>(R.id.tv_items)
        val list = TvList<Album>(R.layout.tv_card) { card, album, _ ->
            albumCard(card, album)
        }
        items.layoutManager = GridLayoutManager(host, host.columns)
        items.adapter = list
        load(note) {
            val all = host.library.allAlbums()
            val matches = DiscDetails.findMatchingAlbums(all, credit)
            list.show(matches)
            if (matches.isEmpty()) {
                note.setText(R.string.tv_empty)
            } else {
                focusOn(items)
            }
        }
    }
}

/** Opens the list of all releases matching [credit]. */
fun TvScreen.openCredit(credit: CreditEntry) = host.push(TvCreditReleases(host, credit))
