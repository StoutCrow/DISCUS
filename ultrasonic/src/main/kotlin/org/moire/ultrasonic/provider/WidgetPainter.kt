/*
 * WidgetPainter.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.appwidget.AppWidgetManager
import android.content.Context
import android.graphics.Color
import android.os.Bundle
import android.util.Size
import android.view.ContextThemeWrapper
import android.view.View.GONE
import android.view.View.VISIBLE
import android.widget.RemoteViews
import androidx.annotation.AttrRes
import androidx.annotation.IdRes
import androidx.core.graphics.ColorUtils
import com.google.android.material.R as MaterialR
import com.google.android.material.color.MaterialColors
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.UiUtil

/** What all widgets know; which of it one shows is in its [WidgetChoices]. */
data class WidgetState(
    val track: Track? = null,
    val playing: Boolean = false,
    val hearted: Boolean = false,
    val shuffled: Boolean = false,
    val coverColor: Int? = null,
    val lyric: String? = null,
    val before: String? = null,
    val after: String? = null,
    val upNext: List<UpNext> = emptyList(),
    val positionMs: Long = 0,
    val durationMs: Long = 0,
    val syncing: String? = null
)

data class WidgetColours(
    val background: Int,
    val text: Int,
    val soft: Int,
    val accent: Int,
    val onAccent: Int
)

/** Draws the player's widget, and what the others have in common with it. */
class WidgetPainter(private val context: Context, private val state: WidgetState) {

    /** For both ways to hold the phone: a home screen that turns picks the other one itself. */
    fun paint(choices: WidgetChoices, options: Bundle): RemoteViews {
        val (upright, wide) = sizesOf(options)
        return RemoteViews(paint(choices, wide), paint(choices, upright))
    }

    fun paint(choices: WidgetChoices, size: Size): RemoteViews {
        val shape = WidgetShape.of(size.width, size.height)
        val views = RemoteViews(context.packageName, shape.layout)
        val colours = coloursOf(choices.background)
        paintBackground(views, shape, choices, colours)
        paintText(views, choices, colours, WidgetShape.hasThirdLine(size.height))
        paintButtons(views, WidgetButton.fitting(choices.buttons, shape.room(size.width)), colours)
        if (shape == WidgetShape.ROW) {
            val text = WidgetShape.hasText(shape, size.width)
            views.setViewVisibility(R.id.appwidget_top, if (text) VISIBLE else GONE)
        }
        WidgetLinks(context).set(views, playerActive = state.track != null)
        return views
    }

    private fun paintBackground(
        views: RemoteViews,
        shape: WidgetShape,
        choices: WidgetChoices,
        colours: WidgetColours
    ) {
        val solid = OPAQUE * (PERCENT - choices.clear) / PERCENT
        val overCover = choices.background == WidgetBackground.COVER
        views.setInt(R.id.widget_bg, "setColorFilter", colours.background)
        if (shape == WidgetShape.SQUARE) {
            views.setInt(R.id.widget_bg, "setImageAlpha", if (overCover) SHADE else solid)
            views.setInt(R.id.widget_cover, "setImageAlpha", if (overCover) solid else OPAQUE)
            setCover(views, R.id.widget_cover)
            return
        }
        setCover(views, R.id.appwidget_coverart)
        paintGround(views, choices, colours)
    }

    /** Behind all that is on the widget. */
    fun paintGround(views: RemoteViews, choices: WidgetChoices, colours: WidgetColours) {
        val solid = OPAQUE * (PERCENT - choices.clear) / PERCENT
        views.setInt(R.id.widget_bg, "setColorFilter", colours.background)
        views.setInt(R.id.widget_bg, "setImageAlpha", solid)
        val behind = choices.background == WidgetBackground.COVER && state.track?.coverArt != null
        views.setViewVisibility(R.id.widget_cover, if (behind) VISIBLE else GONE)
        views.setViewVisibility(R.id.widget_shade, if (behind) VISIBLE else GONE)
        if (!behind) return
        setCover(views, R.id.widget_cover)
        views.setInt(R.id.widget_cover, "setImageAlpha", solid)
        views.setInt(R.id.widget_shade, "setColorFilter", Color.BLACK)
        views.setInt(R.id.widget_shade, "setImageAlpha", SHADE)
    }

    private fun setCover(views: RemoteViews, @IdRes id: Int) {
        val uri = AlbumArtContentProvider.mapArtworkToContentProviderUri(state.track)
        if (uri != null) {
            views.setImageViewUri(id, uri)
        } else {
            views.setImageViewResource(id, R.drawable.widget_no_cover)
        }
    }

    private fun paintText(
        views: RemoteViews,
        choices: WidgetChoices,
        colours: WidgetColours,
        thirdLine: Boolean
    ) {
        val track = state.track
        val line = state.lyric.takeIf { choices.lyrics } ?: state.syncing.takeIf { choices.syncing }
        views.setTextViewText(
            R.id.title,
            track?.title ?: context.getText(R.string.widget_nothing_playing)
        )
        views.setTextViewText(R.id.artist, track?.artist)
        views.setTextViewText(R.id.widget_line, line)
        val artist = track?.artist != null && (thirdLine || line == null)
        views.setViewVisibility(R.id.artist, if (artist) VISIBLE else GONE)
        views.setViewVisibility(R.id.widget_line, if (line != null) VISIBLE else GONE)
        views.setTextColor(R.id.title, colours.text)
        views.setTextColor(R.id.artist, colours.soft)
        views.setTextColor(R.id.widget_line, colours.text)
    }

    /** The song's name with one more line; nothing is said about lyrics or syncing. */
    fun paintSong(views: RemoteViews, colours: WidgetColours, details: String?) {
        val title = state.track?.title ?: context.getText(R.string.widget_nothing_playing)
        views.setTextViewText(R.id.title, title)
        views.setTextColor(R.id.title, colours.text)
        views.setTextViewText(R.id.artist, details)
        views.setTextColor(R.id.artist, colours.soft)
    }

    fun paintButtons(views: RemoteViews, shown: Set<WidgetButton>, colours: WidgetColours) {
        views.setImageViewResource(
            R.id.control_play,
            if (state.playing) R.drawable.widget_ic_pause else R.drawable.widget_ic_play
        )
        views.setInt(R.id.control_play_bg, "setColorFilter", colours.accent)
        views.setInt(R.id.control_play, "setColorFilter", colours.onAccent)
        WidgetButton.entries.forEach {
            views.setViewVisibility(it.id, if (it in shown) VISIBLE else GONE)
            views.setInt(it.id, "setColorFilter", colours.text)
        }
        views.setInt(R.id.control_shuffle, "setImageAlpha", if (state.shuffled) OPAQUE else FAINT)
        if (state.shuffled) views.setInt(R.id.control_shuffle, "setColorFilter", colours.accent)
        if (!state.hearted) return
        views.setImageViewResource(R.id.control_heart, R.drawable.widget_ic_heart_full)
        views.setInt(R.id.control_heart, "setColorFilter", colours.accent)
    }

    /**
     * The app's own theme and accent, lightly tinted by the cover where that is chosen, or white
     * on the darkened cover. Every colour is set, the text too: a colour left to the layout is
     * picked by the home screen, whose light or dark mode can differ from the background's.
     */
    fun coloursOf(background: WidgetBackground): WidgetColours {
        val cover = state.coverColor
        if (background == WidgetBackground.COVER) {
            val accent = CoverColor.accent(
                DIMMED_WHITE,
                Color.WHITE,
                cover ?: Color.WHITE,
                ICON_CONTRAST
            )
            val soft = ColorUtils.blendARGB(DIMMED_WHITE, Color.WHITE, SOFTER)
            return WidgetColours(Color.BLACK, Color.WHITE, soft, accent, on(accent))
        }
        // Not the user's style here: setting the same one again below would do nothing.
        val themed = ContextThemeWrapper(context, R.style.UltrasonicTheme_Base)
        UiUtil.applyTheme(themed)
        fun colour(@AttrRes attr: Int) = MaterialColors.getColor(themed, attr, Color.GRAY)

        val text = colour(MaterialR.attr.colorOnSurface)
        val plain = colour(MaterialR.attr.colorSurfaceContainer)
        if (cover == null || background == WidgetBackground.THEME) {
            return WidgetColours(
                plain,
                text,
                ColorUtils.blendARGB(plain, text, SOFTER),
                colour(androidx.appcompat.R.attr.colorPrimary),
                colour(MaterialR.attr.colorOnPrimary)
            )
        }
        val tinted = tinted(plain, cover, text)
        val accent = CoverColor.accent(tinted, text, cover, ICON_CONTRAST)
        return WidgetColours(
            tinted,
            text,
            ColorUtils.blendARGB(tinted, text, SOFTER),
            accent,
            on(accent)
        )
    }

    private fun on(accent: Int) =
        if (ColorUtils.calculateLuminance(accent) > LUMINANCE_SPLIT) Color.BLACK else Color.WHITE

    companion object {
        // How much of the cover's colour the background takes: as much as keeps text readable.
        private val TINT_AMOUNTS = listOf(0.4f, 0.3f, 0.2f, 0.12f)
        private const val READABLE = 7.0

        // More than icons need at least: a home screen is looked at from further away.
        private const val ICON_CONTRAST = 4.5
        private const val SOFTER = 0.8f
        private const val LUMINANCE_SPLIT = 0.5
        private const val OPAQUE = 255
        private const val PERCENT = 100
        private const val FAINT = 140

        // Black over a cover, so that white text is readable even where the cover is white:
        // that then looks like DIMMED_WHITE.
        private const val SHADE = 166
        private const val DIMMED_WHITE = 0xFF595959.toInt()

        private val UNKNOWN = Size(320, 60)

        /** [background] with as much of [cover] in it as leaves [text] easy to read. */
        internal fun tinted(background: Int, cover: Int, text: Int): Int = TINT_AMOUNTS
            .map { ColorUtils.blendARGB(background, cover, it) }
            .firstOrNull { ColorUtils.calculateContrast(text, it) >= READABLE } ?: background

        /** The widget's size in dp with the phone upright, and lying. */
        fun sizesOf(options: Bundle): Pair<Size, Size> {
            fun size(width: String, height: String) =
                Size(options.getInt(width), options.getInt(height))
                    .takeIf { it.width > 0 && it.height > 0 } ?: UNKNOWN
            return size(
                AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH,
                AppWidgetManager.OPTION_APPWIDGET_MAX_HEIGHT
            ) to size(
                AppWidgetManager.OPTION_APPWIDGET_MAX_WIDTH,
                AppWidgetManager.OPTION_APPWIDGET_MIN_HEIGHT
            )
        }
    }
}
