/*
 * WidgetChoices.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.content.Context
import android.content.SharedPreferences
import androidx.annotation.DrawableRes
import androidx.annotation.IdRes
import androidx.annotation.LayoutRes
import androidx.annotation.StringRes
import androidx.core.content.edit
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.ThemeSettings

enum class WidgetBackground { THEME, COVER_COLOUR, COVER }

/** The buttons beside play, in the order they stand in. */
enum class WidgetButton(
    @param:IdRes val id: Int,
    @param:StringRes val title: Int,
    @param:DrawableRes val icon: Int,
    /** Where there is no room for all, the lowest ones stay. */
    private val rank: Int
) {
    HEART(R.id.control_heart, R.string.widget_heart, R.drawable.widget_ic_heart, 2),
    BACK(R.id.control_back, R.string.widget_back, R.drawable.widget_ic_back, 4),
    PREVIOUS(R.id.control_previous, R.string.widget_previous, R.drawable.widget_ic_prev, 1),
    NEXT(R.id.control_next, R.string.widget_next, R.drawable.widget_ic_next, 0),
    FORWARD(R.id.control_forward, R.string.widget_forward, R.drawable.widget_ic_forward, 3),
    SHUFFLE(R.id.control_shuffle, R.string.widget_shuffle, R.drawable.widget_ic_shuffle, 5);

    companion object {
        fun fitting(chosen: Set<WidgetButton>, room: Int): Set<WidgetButton> =
            chosen.sortedBy { it.rank }.take(room.coerceAtLeast(0)).toSet()
    }
}

/** How a widget is laid out, which follows from its size in dp. */
enum class WidgetShape(@param:LayoutRes val layout: Int, private val taken: Int) {
    ROW(R.layout.appwidget_row, taken = 224),
    CARD(R.layout.appwidget_card, taken = 184),
    SQUARE(R.layout.appwidget_square, taken = 64);

    /** How many buttons go beside play; [taken] is what the rest of the widget needs. */
    fun room(width: Int): Int = (width - taken) / BUTTON

    companion object {
        private const val BUTTON = 48
        private const val TWO_ROWS = 110
        private const val THREE_ROWS = 190
        private const val THREE_LINES = 135
        private const val WIDE = 250
        private const val TEXT_FROM = 220

        // One cell of the home screen is some 90 wide and 70 to 120 high.
        fun of(width: Int, height: Int): WidgetShape = when {
            height >= THREE_ROWS -> SQUARE
            height >= TWO_ROWS && width >= WIDE -> CARD
            else -> ROW
        }

        /** Whether another line of text fits under the artist. */
        fun hasThirdLine(height: Int) = height >= THREE_LINES

        /** The smallest row has only the cover and play. */
        fun hasText(shape: WidgetShape, width: Int) = shape != ROW || width >= TEXT_FROM
    }
}

/** What one widget shows; each has its own. */
data class WidgetChoices(
    val background: WidgetBackground = WidgetBackground.COVER_COLOUR,
    /** How much of the home screen is seen through the background, in percent. */
    val clear: Int = 0,
    val buttons: Set<WidgetButton> = setOf(WidgetButton.PREVIOUS, WidgetButton.NEXT),
    val syncing: Boolean = true,
    val lyrics: Boolean = false,
    /** What is picked for each [WidgetOption] of the other widgets, by its key. */
    val more: Map<String, List<String>> = emptyMap()
) {
    fun encode(): String = listOf(
        background.name,
        clear,
        buttons.joinToString(",") { it.name },
        syncing,
        lyrics,
        more.entries.joinToString(";") { (key, picked) -> key + "=" + picked.joinToString(",") }
    ).joinToString("|")

    companion object {
        private const val BEFORE_LINES = 3

        /** More than this and nothing can be read on a bright home screen. */
        const val MOST_CLEAR = 80

        // The last one is new: a widget of an older version has one part less.
        private const val PARTS = 6

        fun parse(text: String?, default: WidgetChoices = WidgetChoices()): WidgetChoices {
            val parts = text?.split('|')?.takeIf { it.size in PARTS - 1..PARTS } ?: return default
            val (background, clear, buttons) = parts
            val (syncing, lyrics) = parts.drop(BEFORE_LINES).map(String::toBoolean)
            return WidgetChoices(
                WidgetBackground.entries.find { it.name == background } ?: default.background,
                (clear.toIntOrNull() ?: 0).coerceIn(0, MOST_CLEAR),
                WidgetButton.entries.filter { it.name in buttons.split(',') }.toSet(),
                syncing,
                lyrics,
                picked(parts.getOrNull(PARTS - 1))
            )
        }

        private fun picked(text: String?): Map<String, List<String>> = text.orEmpty().split(';')
            .filter { '=' in it }
            .associate { it.substringBefore('=') to it.substringAfter('=').split(',') }
    }
}

/** The choices of all widgets on the home screen. */
object WidgetStore {
    private val count = MutableStateFlow(0)

    /** Changes whenever a choice does. */
    val changes: StateFlow<Int> = count

    private fun saved(context: Context): SharedPreferences =
        context.getSharedPreferences("widgets", Context.MODE_PRIVATE)

    fun of(context: Context, id: Int): WidgetChoices {
        val plain = if (ThemeSettings.coverColours) {
            WidgetBackground.COVER_COLOUR
        } else {
            WidgetBackground.THEME
        }
        val own = saved(context).getString("$id", null) ?: fromBackup(context, id)
        return WidgetChoices.parse(own, WidgetChoices(background = plain))
    }

    /** A widget that is put on the home screen after a restore looks as it did in the backup. */
    private fun fromBackup(context: Context, id: Int): String? {
        val kind = WidgetKind.of(context, id) ?: return null
        val kept = kept(context, kind)
        return kept.getOrNull(kind.ids(context).indexOf(id)) ?: kept.lastOrNull()
    }

    /** What a restored backup held for the widgets of this [kind], one by one. */
    fun kept(context: Context, kind: WidgetKind): List<String> =
        saved(context).getString("kind:$kind", null)?.lines().orEmpty()

    fun keep(context: Context, kind: WidgetKind, choices: List<String>) {
        saved(context).edit {
            if (choices.isEmpty()) {
                remove("kind:$kind")
            } else {
                putString("kind:$kind", choices.joinToString("\n"))
            }
        }
        count.update { it + 1 }
    }

    fun set(context: Context, id: Int, choices: WidgetChoices) {
        saved(context).edit { putString("$id", choices.encode()) }
        count.update { it + 1 }
    }

    fun forget(context: Context, ids: IntArray) {
        saved(context).edit { ids.forEach { remove("$it") } }
        count.update { it + 1 }
    }

    /** Another widget is there: who follows the changes has to look again. */
    fun touch() = count.update { it + 1 }

    /** Those that show the player. */
    fun ids(context: Context): IntArray = WidgetKind.PLAYER.ids(context)

    /** Whether one of the widgets that show the player is like this. */
    fun any(context: Context, test: (WidgetChoices) -> Boolean) =
        ids(context).any { test(of(context, it)) }
}
