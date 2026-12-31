/*
 * WidgetKind.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import androidx.annotation.StringRes
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.service.QuickAction

/** Something to choose about a widget: up to [most] of the [values], and [default] at first. */
class WidgetOption(
    val key: String,
    @param:StringRes val title: Int,
    val values: List<Value>,
    val default: List<String> = values.take(1).map { it.key },
    val most: Int = 1
) {
    class Value(val key: String, @param:StringRes val title: Int)

    fun picked(more: Map<String, List<String>>): List<String> = more[key].orEmpty()
        .filter { name -> values.any { it.key == name } }
        .take(most)
        .ifEmpty { default }

    /** What is picked once [name] is switched [on] or off; at least one always stays. */
    fun with(now: List<String>, name: String, on: Boolean): List<String> = when {
        most == 1 -> listOf(name)
        on -> (now + name).takeLast(most).let { new -> values.map { it.key }.filter(new::contains) }
        else -> (now - name).ifEmpty { now }
    }
}

private fun value(key: Enum<*>, @StringRes title: Int) = WidgetOption.Value(key.name, title)

/** Which albums the Albums widget shows. */
enum class ShelfSource(@param:StringRes val title: Int, val type: AlbumListType? = null) {
    RECENT(R.string.widget_shelf_recent),
    STARRED(R.string.widget_shelf_starred, AlbumListType.STARRED),
    NEWEST(R.string.widget_shelf_newest, AlbumListType.NEWEST),
    FREQUENT(R.string.widget_shelf_frequent, AlbumListType.FREQUENT),
    RANDOM(R.string.widget_shelf_random, AlbumListType.RANDOM)
}

enum class ShelfTap { PLAY, OPEN }

enum class WidgetSwitch { SHOW, HIDE }

enum class WidgetMachine { SAME, VINYL, CD, CASSETTE }

enum class WidgetLetters { NORMAL, LARGE }

/** Around the line being sung. */
enum class WidgetLines { ONE, THREE }

enum class WidgetPeriod(@param:StringRes val title: Int, val days: Int) {
    TODAY(R.string.widget_period_today, 0),
    WEEK(R.string.history_week, 7),
    MONTH(R.string.history_month, 30),
    YEAR(R.string.history_year, 365)
}

/** The choices that only some widgets have. */
object WidgetOptions {
    private const val MOST_ACTIONS = 8
    private const val MOST_SHELVES = 3

    val source = WidgetOption(
        "source",
        R.string.widget_option_source,
        ShelfSource.entries.map { value(it, it.title) },
        listOf(ShelfSource.RECENT.name, ShelfSource.STARRED.name),
        MOST_SHELVES
    )
    val tap = WidgetOption(
        "tap",
        R.string.widget_option_tap,
        listOf(
            value(ShelfTap.PLAY, R.string.widget_tap_play),
            value(ShelfTap.OPEN, R.string.widget_tap_open)
        )
    )
    val names = switch("names", R.string.widget_option_names)
    val covers = switch("covers", R.string.widget_option_covers)
    val labels = switch("labels", R.string.widget_option_labels)
    val machine = WidgetOption(
        "machine",
        R.string.widget_option_machine,
        listOf(
            value(WidgetMachine.SAME, R.string.widget_machine_same),
            value(WidgetMachine.VINYL, R.string.car_look_vinyl),
            value(WidgetMachine.CD, R.string.car_look_cd),
            value(WidgetMachine.CASSETTE, R.string.car_look_cassette)
        )
    )
    val actions = WidgetOption(
        "actions",
        R.string.widget_buttons,
        QuickAction.entries.map { value(it, it.title) },
        listOf(
            QuickAction.SHUFFLE_ALL,
            QuickAction.FAVOURITES,
            QuickAction.ON_REPEAT,
            QuickAction.FROM_PC
        ).map { it.name },
        MOST_ACTIONS
    )
    val letters = WidgetOption(
        "letters",
        R.string.widget_option_letters,
        listOf(
            value(WidgetLetters.NORMAL, R.string.widget_letters_normal),
            value(WidgetLetters.LARGE, R.string.widget_letters_large)
        )
    )
    val lines = WidgetOption(
        "lines",
        R.string.widget_lines,
        listOf(
            value(WidgetLines.THREE, R.string.widget_lines_three),
            value(WidgetLines.ONE, R.string.widget_lines_one)
        )
    )
    val period = WidgetOption(
        "period",
        R.string.widget_option_period,
        WidgetPeriod.entries.map { value(it, it.title) },
        listOf(WidgetPeriod.WEEK.name)
    )

    private fun switch(key: String, @StringRes title: Int) = WidgetOption(
        key,
        title,
        listOf(
            value(WidgetSwitch.SHOW, R.string.widget_show),
            value(WidgetSwitch.HIDE, R.string.widget_hide)
        )
    )
}

/** The widgets there are. */
enum class WidgetKind(
    val provider: Class<out AppWidgetProvider>,
    @param:StringRes val title: Int,
    val options: List<WidgetOption> = emptyList()
) {
    PLAYER(UltrasonicAppWidgetProvider::class.java, R.string.widget_kind_player),
    ALBUMS(
        AlbumsWidget::class.java,
        R.string.widget_kind_albums,
        listOf(WidgetOptions.source, WidgetOptions.tap, WidgetOptions.names)
    ),
    QUEUE(QueueWidget::class.java, R.string.widget_kind_queue, listOf(WidgetOptions.covers)),
    ANALOG(AnalogWidget::class.java, R.string.stage_analog, listOf(WidgetOptions.machine)),
    BUTTONS(
        ButtonsWidget::class.java,
        R.string.widget_kind_buttons,
        listOf(WidgetOptions.actions, WidgetOptions.labels)
    ),
    LYRICS(
        LyricsWidget::class.java,
        R.string.download_menu_lyrics,
        listOf(WidgetOptions.letters, WidgetOptions.lines)
    ),
    LISTENING(
        ListeningWidget::class.java,
        R.string.widget_kind_listening,
        listOf(WidgetOptions.period)
    );

    /** Whether the buttons beside play can be chosen. */
    val hasPlayerButtons get() = this == PLAYER || this == ANALOG

    fun ids(context: Context): IntArray = AppWidgetManager.getInstance(context)
        ?.getAppWidgetIds(ComponentName(context, provider)) ?: IntArray(0)

    companion object {
        /** Null when there is no such widget any more. */
        fun of(context: Context, id: Int): WidgetKind? {
            val name = AppWidgetManager.getInstance(context)
                ?.getAppWidgetInfo(id)?.provider?.className
            return entries.find { it.provider.name == name }
        }

        fun all(context: Context): List<Pair<WidgetKind, Int>> =
            entries.flatMap { kind -> kind.ids(context).map { kind to it } }
    }
}
