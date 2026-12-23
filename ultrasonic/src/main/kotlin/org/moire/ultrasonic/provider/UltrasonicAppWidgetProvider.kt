/*
 * UltrasonicAppWidgetProvider.kt
 * Copyright (C) 2009-2022 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.BitmapFactory
import android.graphics.Color
import android.os.Bundle
import android.view.ContextThemeWrapper
import android.view.KeyEvent
import android.view.View.GONE
import android.view.View.VISIBLE
import android.widget.RemoteViews
import androidx.annotation.AttrRes
import androidx.core.graphics.ColorUtils
import com.google.android.material.R as MaterialR
import com.google.android.material.color.MaterialColors
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.NavigationActivity
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.receiver.UltrasonicIntentReceiver
import org.moire.ultrasonic.service.PlaybackStateSerializer
import org.moire.ultrasonic.util.Constants
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.ThemeSettings
import org.moire.ultrasonic.util.UiUtil
import timber.log.Timber

/**
 * Widget Provider for the now-playing widget: one resizable layout (a row, or a taller card).
 */
open class UltrasonicAppWidgetProvider : AppWidgetProvider() {

    override fun onUpdate(
        context: Context,
        appWidgetManager: AppWidgetManager,
        appWidgetIds: IntArray
    ) {
        updateTrackAndState(context, appWidgetIds)
        restoreTrack(context)
    }

    override fun onAppWidgetOptionsChanged(
        context: Context?,
        appWidgetManager: AppWidgetManager?,
        appWidgetId: Int,
        newOptions: Bundle?
    ) {
        updateTrackAndState(context!!, intArrayOf(appWidgetId))
        restoreTrack(context)
    }

    companion object {
        private const val CARD_MIN_HEIGHT_DP = 110

        // What takes room before the skip buttons do: margins, cover and play, and in the row
        // also enough of the title to read it.
        private const val CARD_FIXED_DP = 184
        private const val ROW_FIXED_DP = 224
        private const val BUTTON_DP = 48

        // How much of the cover's colour the background takes: as much as keeps text readable.
        private val TINT_AMOUNTS = listOf(0.4f, 0.3f, 0.2f, 0.12f)
        private const val READABLE = 7.0
        private const val SOFTER = 0.8f
        private const val LUMINANCE_SPLIT = 0.5
        private const val COVER_SAMPLE = 4
        private const val REQUEST_OPEN = 10
        private const val REQUEST_PLAY = 11
        private const val REQUEST_NEXT = 12
        private const val REQUEST_PREVIOUS = 13

        @Volatile
        private var isPlaying: Boolean = false

        @Volatile
        private var track: Track? = null

        @Volatile
        private var coverColor: Int? = null

        // Whether [track] is known, from the player or from the saved queue.
        @Volatile
        private var trackKnown = false

        private val worker by lazy { Executors.newSingleThreadScheduledExecutor() }
        private val repaintWaits = AtomicBoolean()

        // A song that starts stops and plays again meanwhile: the widget shows how it ends.
        private const val REPAINT_MS = 250L

        // Decoding a cover is heavy: only once the player has glided to the song.
        private const val COLOUR_MS = 900L

        /** Repaints the widgets soon, off the main thread and once for all changes until then. */
        private fun repaintSoon(context: Context) {
            if (repaintWaits.getAndSet(true)) return
            worker.schedule({
                repaintWaits.set(false)
                try {
                    if (hasInstances(context)) updateTrackAndState(context, null)
                } catch (all: Exception) {
                    Timber.w(all, "Widget: could not repaint")
                }
            }, REPAINT_MS, TimeUnit.MILLISECONDS)
        }

        /**
         * Pushes the current track details to the widgets
         */
        fun notifyTrackChange(context: Context, currentSong: Track?) {
            track = currentSong
            trackKnown = true
            // The last cover's colour stays until this one's is read.
            val tint = currentSong?.coverArt != null && coverTintEnabled()
            if (!tint) coverColor = null
            // The widget won't update correctly if only the track or the state is updated
            repaintSoon(context)
            if (currentSong != null && tint) loadCoverColor(context, currentSong)
        }

        /**
         * Pushes the current player state to the widgets
         */
        fun notifyPlayerStateChange(context: Context, isPlaying: Boolean) {
            this.isPlaying = isPlaying
            // The widget won't update correctly if only the track or the state is updated
            repaintSoon(context)
        }

        private fun coverTintEnabled() = ThemeSettings.coverColours

        /**
         * After a restart the player has not reported a song yet: shows the one from the saved
         * queue, which is also the one the play button resumes.
         */
        private fun restoreTrack(context: Context) {
            if (trackKnown) return
            worker.execute {
                val saved = try {
                    PlaybackStateSerializer(context).deserializeNow()
                } catch (all: Exception) {
                    Timber.w(all, "Widget: could not read the saved queue")
                    null
                }
                val song = saved?.songs?.getOrNull(saved.currentPlayingIndex) ?: return@execute
                if (!trackKnown) notifyTrackChange(context, song)
            }
        }

        /** Reads the cover off the main thread, then repaints the widgets with its colour. */
        private fun loadCoverColor(context: Context, song: Track) {
            worker.schedule({
                // Someone skips on, or there is no widget to colour.
                if (track === song && hasInstances(context)) {
                    val colour = try {
                        readCoverColor(context, song)
                    } catch (all: Exception) {
                        Timber.w(all, "Widget: could not read cover colour")
                        null
                    }
                    if (track === song) {
                        coverColor = colour
                        updateTrackAndState(context, null)
                    }
                }
            }, COLOUR_MS, TimeUnit.MILLISECONDS)
        }

        private fun readCoverColor(context: Context, song: Track): Int? {
            val uri = AlbumArtContentProvider.mapArtworkToContentProviderUri(song) ?: return null
            val options = BitmapFactory.Options().apply { inSampleSize = COVER_SAMPLE }
            val bitmap = context.contentResolver.openInputStream(uri)?.use {
                BitmapFactory.decodeStream(it, null, options)
            } ?: return null
            return CoverColor.dominant(bitmap).also { bitmap.recycle() }
        }

        /**
         * Send the track and the player state to the widgets
         */
        private fun updateTrackAndState(context: Context, appWidgetIds: IntArray? = null) {
            val manager = AppWidgetManager.getInstance(context) ?: return
            val widgetIds = appWidgetIds ?: manager.getAppWidgetIds(
                ComponentName(context, UltrasonicAppWidgetProvider::class.java)
            )
            widgetIds.forEach {
                val options = manager.getAppWidgetOptions(it)
                val minHeight = options.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_HEIGHT)
                val minWidth = options.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH)
                val card = minHeight >= CARD_MIN_HEIGHT_DP
                val layoutId = if (card) R.layout.appwidget_card else R.layout.appwidget_row
                val views = RemoteViews(context.packageName, layoutId)
                updateTrack(context, views, track)
                updatePlayerState(views, isPlaying)
                updateColours(context, views)
                val room = minWidth - if (card) CARD_FIXED_DP else ROW_FIXED_DP
                val next = if (room >= BUTTON_DP) VISIBLE else GONE
                val previous = if (room >= 2 * BUTTON_DP) VISIBLE else GONE
                views.setViewVisibility(R.id.control_next, next)
                views.setViewVisibility(R.id.control_previous, previous)
                manager.updateAppWidget(it, views)
            }
        }

        /**
         * Check against [AppWidgetManager] if there are any instances of this widget.
         */
        private fun hasInstances(context: Context): Boolean {
            val manager = AppWidgetManager.getInstance(context) ?: return false
            return manager.getAppWidgetIds(
                ComponentName(context, UltrasonicAppWidgetProvider::class.java)
            ).isNotEmpty()
        }

        /** Repaints the widgets after a change of theme, accent or cover colours. */
        fun refresh(context: Context) {
            if (!hasInstances(context)) return
            updateTrackAndState(context, null)
            val song = track
            if (song != null && coverColor == null && coverTintEnabled()) {
                loadCoverColor(context, song)
            }
        }

        /**
         * The app's own theme and accent, lightly tinted by the cover when cover colours are on.
         * Every colour is set here, the text too: a colour left to the layout is picked by the
         * home screen, whose light or dark mode can differ from the one the background got.
         */
        private fun updateColours(context: Context, views: RemoteViews) {
            // Not the user's style here: setting the same one again below would do nothing.
            val themed = ContextThemeWrapper(context, R.style.UltrasonicTheme_Base)
            UiUtil.applyTheme(themed)
            fun colour(@AttrRes attr: Int) = MaterialColors.getColor(themed, attr, Color.GRAY)

            val text = colour(MaterialR.attr.colorOnSurface)
            var background = colour(MaterialR.attr.colorSurfaceContainer)
            var accent = colour(androidx.appcompat.R.attr.colorPrimary)
            var onAccent = colour(MaterialR.attr.colorOnPrimary)
            val cover = coverColor
            if (cover != null && coverTintEnabled()) {
                background = tinted(background, cover, text)
                accent = CoverColor.accent(background, text, cover)
                onAccent = if (ColorUtils.calculateLuminance(accent) > LUMINANCE_SPLIT) {
                    Color.BLACK
                } else {
                    Color.WHITE
                }
            }
            views.setInt(R.id.widget_bg, "setColorFilter", background)
            views.setInt(R.id.control_play_bg, "setColorFilter", accent)
            views.setInt(R.id.control_play, "setColorFilter", onAccent)
            views.setTextColor(R.id.title, text)
            views.setTextColor(R.id.artist, ColorUtils.blendARGB(background, text, SOFTER))
            views.setInt(R.id.control_previous, "setColorFilter", text)
            views.setInt(R.id.control_next, "setColorFilter", text)
        }

        /** [background] with as much of [cover] in it as leaves [text] easy to read. */
        internal fun tinted(background: Int, cover: Int, text: Int): Int = TINT_AMOUNTS
            .map { ColorUtils.blendARGB(background, cover, it) }
            .firstOrNull { ColorUtils.calculateContrast(text, it) >= READABLE } ?: background

        /**
         * Update Player state in widgets
         */
        private fun updatePlayerState(views: RemoteViews, isPlaying: Boolean) {
            views.setImageViewResource(
                R.id.control_play,
                if (isPlaying) R.drawable.widget_ic_pause else R.drawable.widget_ic_play
            )
        }

        /**
         * Update Track details in widgets
         */
        private fun updateTrack(context: Context, views: RemoteViews, currentSong: Track?) {
            if (currentSong == null) {
                views.setTextViewText(R.id.title, context.getText(R.string.widget_nothing_playing))
                views.setViewVisibility(R.id.artist, GONE)
                views.setImageViewResource(R.id.appwidget_coverart, R.drawable.widget_no_cover)
            } else {
                views.setTextViewText(R.id.title, currentSong.title)
                views.setTextViewText(R.id.artist, currentSong.artist)
                views.setViewVisibility(R.id.artist, VISIBLE)
                try {
                    val uri = AlbumArtContentProvider.mapArtworkToContentProviderUri(currentSong)
                    if (uri != null) {
                        views.setImageViewUri(R.id.appwidget_coverart, uri)
                    } else {
                        views.setImageViewResource(
                            R.id.appwidget_coverart,
                            R.drawable.widget_no_cover
                        )
                    }
                } catch (all: Exception) {
                    Timber.e(all, "Failed to load cover art")
                    views.setImageViewResource(R.id.appwidget_coverart, R.drawable.widget_no_cover)
                }
            }
            linkButtons(context, views, currentSong != null)
        }

        private fun mediaKeyIntent(
            context: Context,
            requestCode: Int,
            keyCode: Int
        ): PendingIntent {
            val intent = Intent(Constants.CMD_PROCESS_KEYCODE)
            intent.component = ComponentName(context, UltrasonicIntentReceiver::class.java)
            intent.putExtra(Intent.EXTRA_KEY_EVENT, KeyEvent(KeyEvent.ACTION_DOWN, keyCode))
            return PendingIntent.getBroadcast(
                context,
                requestCode,
                intent,
                PendingIntent.FLAG_IMMUTABLE
            )
        }

        /**
         * Link up various button actions using [PendingIntent].
         */
        private fun linkButtons(context: Context, views: RemoteViews, playerActive: Boolean) {
            val intent = Intent(context, NavigationActivity::class.java)
                .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP)
            if (playerActive) intent.putExtra(Constants.INTENT_SHOW_PLAYER, true)
            intent.action = Intent.ACTION_MAIN
            intent.addCategory(Intent.CATEGORY_LAUNCHER)
            val open = PendingIntent.getActivity(
                context,
                REQUEST_OPEN,
                intent,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
            views.setOnClickPendingIntent(R.id.appwidget_coverart, open)
            views.setOnClickPendingIntent(R.id.appwidget_top, open)

            // Emulate media button clicks.
            views.setOnClickPendingIntent(
                R.id.control_play,
                mediaKeyIntent(context, REQUEST_PLAY, KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE)
            )
            views.setOnClickPendingIntent(
                R.id.control_next,
                mediaKeyIntent(context, REQUEST_NEXT, KeyEvent.KEYCODE_MEDIA_NEXT)
            )
            views.setOnClickPendingIntent(
                R.id.control_previous,
                mediaKeyIntent(context, REQUEST_PREVIOUS, KeyEvent.KEYCODE_MEDIA_PREVIOUS)
            )
        }
    }
}
