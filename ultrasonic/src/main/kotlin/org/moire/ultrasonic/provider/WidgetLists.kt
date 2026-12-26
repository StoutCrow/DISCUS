/*
 * WidgetLists.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.content.Context
import android.content.Intent
import android.os.Build
import android.view.View.GONE
import android.view.View.VISIBLE
import android.widget.RemoteViews
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import org.koin.core.component.KoinComponent
import org.koin.core.component.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.LastPlayed
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.PlayedPage
import org.moire.ultrasonic.util.SongText

/** A row or a cell, and what a tap on it does. */
private class WidgetItem(val views: RemoteViews, val tap: Intent)

/** Scrolls where Android lets an app hand over the whole list; else as many as fit. */
private fun WidgetFrame.fill(
    views: RemoteViews,
    items: List<WidgetItem>,
    columns: Int,
    rows: Int,
    opens: Boolean = false
) {
    val scrolls = Build.VERSION.SDK_INT >= Build.VERSION_CODES.S
    views.setViewVisibility(R.id.widget_scroll, if (scrolls) VISIBLE else GONE)
    views.setViewVisibility(R.id.widget_rows, if (scrolls) GONE else VISIBLE)
    if (scrolls) {
        val list = RemoteViews.RemoteCollectionItems.Builder().setHasStableIds(false)
        items.forEachIndexed { index, item ->
            item.views.setOnClickFillInIntent(R.id.widget_item, item.tap)
            list.addItem(index.toLong(), item.views)
        }
        views.setPendingIntentTemplate(R.id.widget_scroll, links.template(opens))
        views.setRemoteAdapter(R.id.widget_scroll, list.setViewTypeCount(1).build())
        return
    }
    views.removeAllViews(R.id.widget_rows)
    items.take(columns * rows).chunked(columns).forEach { cells ->
        val row = RemoteViews(context.packageName, R.layout.widget_row)
        cells.forEach { item ->
            item.views.setOnClickPendingIntent(R.id.widget_item, links.tap(item.tap, opens))
            row.addView(R.id.widget_row, item.views)
        }
        repeat(columns - cells.size) {
            row.addView(R.id.widget_row, RemoteViews(context.packageName, R.layout.widget_gap))
        }
        views.addView(R.id.widget_rows, row)
    }
}

/** The albums and playlists of the shelves. Asked again only after a while, or when one plays. */
object WidgetShelves : KoinComponent {
    private class Shelf(val pages: List<PlayedPage>, val at: Long, val server: Int)

    private const val MOST = 18
    private val OLD_MS = TimeUnit.MINUTES.toMillis(30)
    private val lastPlayed: LastPlayed by inject()
    private val albums: LibraryAlbums by inject()
    private val servers: ActiveServerProvider by inject()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val shelves = ConcurrentHashMap<ShelfSource, Shelf>()
    private val loading = ConcurrentHashMap.newKeySet<ShelfSource>()

    /** What is known now, or null; what is missing or old is loaded, then the widgets change. */
    fun of(context: Context, source: ShelfSource): List<PlayedPage>? {
        val server = servers.getActiveServer().id
        val known = shelves[source]?.takeIf { it.server == server }
        val now = System.currentTimeMillis()
        if (known == null || now - known.at > OLD_MS) load(context, source, server)
        return known?.pages
    }

    /** Another album plays: what was played last is different now. */
    fun playedOn() {
        shelves.remove(ShelfSource.RECENT)?.let { old ->
            shelves[ShelfSource.RECENT] = Shelf(old.pages, 0, old.server)
        }
    }

    private fun load(context: Context, source: ShelfSource, server: Int) {
        if (!loading.add(source)) return
        scope.launch {
            try {
                val pages = source.type?.let { type -> pagesOf(type, server) }
                    ?: lastPlayed.load(MOST)
                shelves[source] = Shelf(pages, System.currentTimeMillis(), server)
            } finally {
                loading.remove(source)
            }
            WidgetPages.repaint(context, setOf(WidgetKind.ALBUMS))
        }
    }

    private suspend fun pagesOf(type: AlbumListType, server: Int) =
        albums.load(type, MOST).mapNotNull { album ->
            SongText.album(album.title)
                ?.let { PlayedPage(album.id, it, isPlaylist = false, server, album) }
        }
}

/** Covers in a grid, under the names of the shelves if there is more than one. */
object AlbumsPage : WidgetPage {
    const val TAB = "tab"
    private const val COVER = 88
    private const val CELL = 100
    private const val NAMES = 34
    private const val TABS = 40
    private const val TABS_FROM = 150
    private const val EDGE = 24
    private val TAB_IDS = listOf(R.id.widget_tab_1, R.id.widget_tab_2, R.id.widget_tab_3)

    private fun sources(frame: WidgetFrame) = WidgetOptions.source.picked(frame.choices.more)
        .mapNotNull { name -> ShelfSource.entries.find { it.name == name } }

    private fun shown(frame: WidgetFrame): ShelfSource {
        val sources = sources(frame)
        val tab = frame.choices.more[TAB]?.firstOrNull()
        return sources.find { it.name == tab } ?: sources.first()
    }

    override suspend fun content(frame: WidgetFrame): Any? =
        WidgetShelves.of(frame.context, shown(frame))?.map { it.id to it.name }

    override suspend fun paint(frame: WidgetFrame): RemoteViews {
        val views = frame.views(R.layout.widget_albums)
        val shown = shown(frame)
        val sources = sources(frame)
        val tabs = sources.size > 1 && frame.size.height >= TABS_FROM
        paintTabs(frame, views, sources.takeIf { tabs }.orEmpty(), shown)
        val pages = WidgetShelves.of(frame.context, shown)
        val empty = if (pages == null) R.string.widget_loading else R.string.widget_shelf_empty
        views.setTextViewText(R.id.widget_empty, frame.context.getText(empty))
        views.setTextColor(R.id.widget_empty, frame.colours.soft)
        views.setViewVisibility(R.id.widget_empty, if (pages.isNullOrEmpty()) VISIBLE else GONE)
        val names = frame.shows(WidgetOptions.names)
        val columns = ((frame.size.width - EDGE) / CELL).coerceAtLeast(1)
        val room = frame.size.height - EDGE - if (tabs) TABS else 0
        val cell = (frame.size.width - EDGE) / columns + if (names) NAMES else 0
        val opens = frame.picked(WidgetOptions.tap) == ShelfTap.OPEN.name
        frame.fill(
            views,
            pages.orEmpty().map { cell(frame, it, names) },
            columns,
            (room / cell).coerceAtLeast(1),
            opens
        )
        return views
    }

    private fun paintTabs(
        frame: WidgetFrame,
        views: RemoteViews,
        tabs: List<ShelfSource>,
        shown: ShelfSource
    ) {
        views.setViewVisibility(R.id.widget_tabs, if (tabs.isEmpty()) GONE else VISIBLE)
        TAB_IDS.forEachIndexed { index, id ->
            val tab = tabs.getOrNull(index)
            views.setViewVisibility(id, if (tab == null) GONE else VISIBLE)
            if (tab == null) return@forEachIndexed
            views.setTextViewText(id, frame.context.getText(tab.title))
            views.setTextColor(
                id,
                if (tab == shown) frame.colours.accent else frame.colours.soft
            )
            val tap = Intent(WidgetTaps.TAB).putExtra(WidgetTaps.INDEX, frame.id)
                .putExtra(WidgetTaps.NAME, tab.name)
            views.setOnClickPendingIntent(id, frame.links.tap(tap))
        }
    }

    private fun cell(frame: WidgetFrame, page: PlayedPage, names: Boolean): WidgetItem {
        val views = RemoteViews(frame.context.packageName, R.layout.widget_cell)
        val cover = WidgetCovers.of(frame.context, page.cover, frame.pixels(COVER))
        if (cover != null) {
            views.setImageViewBitmap(R.id.widget_item_cover, cover)
        } else {
            views.setImageViewResource(R.id.widget_item_cover, R.drawable.widget_no_cover)
        }
        views.setContentDescription(R.id.widget_item_cover, page.name)
        views.setTextViewText(R.id.widget_item_title, page.name)
        views.setTextColor(R.id.widget_item_title, frame.colours.text)
        views.setViewVisibility(R.id.widget_item_title, if (names) VISIBLE else GONE)
        val tap = Intent(WidgetTaps.PLAY_PAGE).putExtra(WidgetTaps.ID, page.id)
            .putExtra(WidgetTaps.NAME, page.name)
            .putExtra(WidgetTaps.PLAYLIST, page.isPlaylist)
        return WidgetItem(views, tap)
    }
}

/** A song of the queue, and where it is in it. */
data class UpNext(val index: Int, val track: Track)

/** The song now and those after it. */
object QueuePage : WidgetPage {
    private const val COVER = 40
    private const val ROW = 56
    private const val EDGE = 8

    override suspend fun content(frame: WidgetFrame): Any =
        frame.state.upNext.map { it.index to it.track.id } to frame.state.playing

    override suspend fun paint(frame: WidgetFrame): RemoteViews {
        val views = frame.views(R.layout.widget_queue)
        val songs = frame.state.upNext
        views.setTextViewText(
            R.id.widget_empty,
            frame.context.getText(R.string.widget_nothing_playing)
        )
        views.setTextColor(R.id.widget_empty, frame.colours.soft)
        views.setViewVisibility(R.id.widget_empty, if (songs.isEmpty()) VISIBLE else GONE)
        val rows = songs.mapIndexed { index, song -> row(frame, song, first = index == 0) }
        frame.fill(views, rows, 1, ((frame.size.height - EDGE) / ROW).coerceAtLeast(1))
        return views
    }

    private fun row(frame: WidgetFrame, song: UpNext, first: Boolean): WidgetItem {
        val track = song.track
        val views = RemoteViews(frame.context.packageName, R.layout.widget_song)
        val covers = frame.shows(WidgetOptions.covers)
        views.setViewVisibility(R.id.widget_item_cover, if (covers) VISIBLE else GONE)
        if (covers) {
            WidgetCovers.of(frame.context, track, frame.pixels(COVER))
                ?.let { views.setImageViewBitmap(R.id.widget_item_cover, it) }
                ?: views.setImageViewResource(R.id.widget_item_cover, R.drawable.widget_no_cover)
        }
        views.setTextViewText(R.id.widget_item_title, track.title)
        views.setTextColor(
            R.id.widget_item_title,
            if (first) frame.colours.accent else frame.colours.text
        )
        val artist = SongText.artists(track.artist)
        val now = when {
            !first -> artist

            else -> SongText.line(
                frame.context.getString(
                    if (frame.state.playing) R.string.widget_now else R.string.widget_paused
                ),
                artist
            )
        }
        views.setTextViewText(R.id.widget_item_text, now)
        views.setTextColor(R.id.widget_item_text, frame.colours.soft)
        val tap = Intent(WidgetTaps.JUMP).putExtra(WidgetTaps.INDEX, song.index)
            .putExtra(WidgetTaps.ID, track.id)
        return WidgetItem(views, tap)
    }
}
