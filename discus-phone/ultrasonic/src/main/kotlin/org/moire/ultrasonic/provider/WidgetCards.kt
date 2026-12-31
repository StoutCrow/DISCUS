/*
 * WidgetCards.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.content.Intent
import android.text.format.DateUtils
import android.util.TypedValue
import android.view.View.GONE
import android.view.View.VISIBLE
import android.widget.RemoteViews
import java.time.LocalDate
import java.time.ZoneId
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.flow.first
import org.koin.core.component.KoinComponent
import org.koin.core.component.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.ListeningStats
import org.moire.ultrasonic.service.PlayHistory
import org.moire.ultrasonic.service.QuickAction
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.view.analog.AnalogLook

/** The record, disc or cassette that plays; the arm or the tape moves on in small steps. */
object AnalogPage : WidgetPage {
    private const val TALL = 200
    private const val EDGE = 24
    private const val CONTROLS = 112
    private const val BESIDE = 160
    private const val PLAY_ONLY = 64
    private const val BUTTON = 48
    private const val LARGEST = 420

    private fun look(frame: WidgetFrame): AnalogLook = when (frame.picked(WidgetOptions.machine)) {
        WidgetMachine.VINYL.name -> AnalogLook.VINYL
        WidgetMachine.CD.name -> AnalogLook.CD
        WidgetMachine.CASSETTE.name -> AnalogLook.CASSETTE
        else -> StageSettings.look
    }

    override suspend fun content(frame: WidgetFrame): Any = with(frame.state) {
        listOf(look(frame), track?.id, playing, hearted, shuffled, positionMs)
    }

    override suspend fun paint(frame: WidgetFrame): RemoteViews {
        val tall = frame.size.height >= TALL
        val views = frame.views(
            if (tall) R.layout.widget_analog_tall else R.layout.widget_analog_wide
        )
        val state = frame.state
        val high = frame.size.height - EDGE - if (tall) CONTROLS else 0
        val wide = frame.size.width - EDGE - if (tall) 0 else BESIDE
        val side = frame.pixels(minOf(high, wide)).coerceIn(1, LARGEST)
        val cover = WidgetCovers.of(frame.context, state.track, side / 2)
        val part = if (state.durationMs > 0) {
            state.positionMs.toDouble() / state.durationMs
        } else {
            0.0
        }
        val deck = WidgetDeck.draw(
            WidgetDeck.Wish(look(frame), side, state.track?.title.orEmpty()),
            cover,
            part
        )
        views.setImageViewBitmap(R.id.widget_deck, deck)
        frame.painter.paintSong(views, frame.colours, place(state))
        val room = if (tall) frame.size.width - PLAY_ONLY else BESIDE - PLAY_ONLY
        frame.painter.paintButtons(
            views,
            WidgetButton.fitting(frame.choices.buttons, room / BUTTON),
            frame.colours
        )
        frame.links.setButtons(views)
        return views
    }

    private fun place(state: WidgetState): String? {
        if (state.durationMs <= 0) return SongText.artists(state.track?.artist)
        return "${time(state.positionMs)} / ${time(state.durationMs)}"
    }

    private fun time(ms: Long) =
        DateUtils.formatElapsedTime(TimeUnit.MILLISECONDS.toSeconds(ms)).removePrefix("0")
}

/** Buttons that each start something. */
object ButtonsPage : WidgetPage {
    private const val EDGE = 24
    private const val LABELLED = 130
    private const val PLAIN = 64

    private fun actions(frame: WidgetFrame) = WidgetOptions.actions.picked(frame.choices.more)
        .mapNotNull(QuickAction::named)

    override suspend fun content(frame: WidgetFrame): Any =
        with(frame.state) { listOf(playing, hearted) }

    override suspend fun paint(frame: WidgetFrame): RemoteViews {
        val views = frame.views(R.layout.widget_quick)
        val labels = frame.shows(WidgetOptions.labels)
        val actions = actions(frame)
        val most = (frame.size.width - EDGE) / if (labels) LABELLED else PLAIN
        val rows = (frame.size.height - EDGE) / PLAIN
        // As square as it goes, and all of them if there is any room for them.
        val columns = maxOf(1, minOf(most, actions.size), ceil(actions.size, maxOf(rows, 1)))
        views.removeAllViews(R.id.widget_rows)
        actions.chunked(columns).forEach { some ->
            val row = RemoteViews(frame.context.packageName, R.layout.widget_quick_row)
            some.forEach { row.addView(R.id.widget_row, button(frame, it, labels)) }
            views.addView(R.id.widget_rows, row)
        }
        return views
    }

    private fun ceil(all: Int, each: Int) = (all + each - 1) / each

    private fun button(frame: WidgetFrame, action: QuickAction, labels: Boolean): RemoteViews {
        val views = RemoteViews(frame.context.packageName, R.layout.widget_quick_button)
        val name = frame.context.getString(action.title)
        views.setImageViewResource(R.id.widget_item_cover, iconOf(frame.state, action))
        views.setInt(R.id.widget_item_cover, "setColorFilter", frame.colours.accent)
        views.setInt(R.id.widget_item_back, "setColorFilter", frame.colours.text)
        views.setTextViewText(R.id.widget_item_title, name)
        views.setTextColor(R.id.widget_item_title, frame.colours.text)
        views.setViewVisibility(R.id.widget_item_title, if (labels) VISIBLE else GONE)
        views.setContentDescription(R.id.widget_item, name)
        val tap = Intent(WidgetTaps.QUICK).putExtra(WidgetTaps.NAME, action.name)
        views.setOnClickPendingIntent(R.id.widget_item, frame.links.tap(tap))
        return views
    }

    private fun iconOf(state: WidgetState, action: QuickAction) = when {
        action == QuickAction.PLAY && state.playing -> R.drawable.widget_ic_pause
        action == QuickAction.HEART && state.hearted -> R.drawable.widget_ic_heart_full
        else -> action.icon
    }
}

/** The line being sung, and those around it. */
object LyricsPage : WidgetPage {
    private const val LARGE = 26f
    private const val NORMAL = 18f
    private const val THREE_FROM = 130

    override suspend fun content(frame: WidgetFrame): Any =
        with(frame.state) { listOf(track?.id, before, lyric, after) }

    override suspend fun paint(frame: WidgetFrame): RemoteViews {
        val views = frame.views(R.layout.widget_lyrics)
        val state = frame.state
        // Without lyrics it still says what plays.
        val line = state.lyric ?: state.track?.title
            ?: frame.context.getString(R.string.widget_nothing_playing)
        val three = frame.picked(WidgetOptions.lines) == WidgetLines.THREE.name &&
            frame.size.height >= THREE_FROM && state.lyric != null
        val large = frame.picked(WidgetOptions.letters) == WidgetLetters.LARGE.name
        val letters = if (large) LARGE else NORMAL
        val below = if (state.lyric == null) SongText.artists(state.track?.artist) else state.after
        val lines = listOf(
            Triple(R.id.widget_before, state.before.takeIf { three }, frame.colours.soft),
            Triple(R.id.widget_line, line, frame.colours.text),
            Triple(
                R.id.widget_after,
                below.takeIf { three || state.lyric == null },
                frame.colours.soft
            )
        )
        lines.forEach { (id, text, colour) ->
            views.setTextViewText(id, text)
            views.setTextColor(id, colour)
            views.setTextViewTextSize(id, TypedValue.COMPLEX_UNIT_SP, letters)
            views.setViewVisibility(id, if (text.isNullOrBlank()) GONE else VISIBLE)
        }
        return views
    }
}

/** How much was played lately, and whose songs the most. */
object ListeningPage : WidgetPage, KoinComponent {
    private const val HEAD = 100
    private const val ROW = 28
    private const val MOST = 5
    private val history: PlayHistory by inject()

    private fun period(frame: WidgetFrame) =
        WidgetPeriod.valueOf(frame.picked(WidgetOptions.period))

    private suspend fun stats(frame: WidgetFrame): ListeningStats {
        val days = period(frame).days
        val since = if (days == 0) {
            LocalDate.now().atStartOfDay(ZoneId.systemDefault()).toInstant().toEpochMilli()
        } else {
            System.currentTimeMillis() - TimeUnit.DAYS.toMillis(days.toLong())
        }
        return ListeningStats(history.since(since).first())
    }

    override suspend fun content(frame: WidgetFrame): Any =
        stats(frame).let { it.songs to TimeUnit.MILLISECONDS.toMinutes(it.playedMs) }

    override suspend fun paint(frame: WidgetFrame): RemoteViews {
        val stats = stats(frame)
        val views = frame.views(R.layout.widget_listening)
        val resources = frame.context.resources
        fun plays(count: Int) = resources.getQuantityString(R.plurals.n_plays, count, count)

        fun show(id: Int, text: String?, colour: Int) {
            views.setTextViewText(id, text)
            views.setTextColor(id, colour)
        }
        show(R.id.widget_period, frame.context.getString(period(frame).title), frame.colours.soft)
        val length = SongText.length(resources, TimeUnit.MILLISECONDS.toSeconds(stats.playedMs))
        val none = frame.context.getString(R.string.widget_listening_none)
        val nothing = stats.songs == 0
        show(R.id.widget_length, length, frame.colours.text)
        views.setViewVisibility(R.id.widget_length, if (nothing) GONE else VISIBLE)
        show(R.id.widget_plays, if (nothing) none else plays(stats.songs), frame.colours.soft)
        views.removeAllViews(R.id.widget_rows)
        val room = ((frame.size.height - HEAD) / ROW).coerceIn(0, MOST)
        stats.topArtists.take(room).forEach { top ->
            val row = RemoteViews(frame.context.packageName, R.layout.widget_top)
            row.setTextViewText(R.id.widget_item_title, SongText.artists(top.play.artist))
            row.setTextColor(R.id.widget_item_title, frame.colours.text)
            row.setTextViewText(R.id.widget_item_text, plays(top.plays))
            row.setTextColor(R.id.widget_item_text, frame.colours.soft)
            views.addView(R.id.widget_rows, row)
        }
        return views
    }
}
