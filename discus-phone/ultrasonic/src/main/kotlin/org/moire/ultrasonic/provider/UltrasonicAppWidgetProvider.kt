/*
 * UltrasonicAppWidgetProvider.kt
 * Copyright (C) 2009-2022 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.graphics.BitmapFactory
import android.os.Bundle
import android.os.PowerManager
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.update
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.PlaybackStateSerializer
import org.moire.ultrasonic.sync.SyncStatus
import org.moire.ultrasonic.sync.SyncStep
import org.moire.ultrasonic.util.CoverColor
import timber.log.Timber

/**
 * Widget Provider for the now-playing widget: it changes its layout with its size ([WidgetShape]).
 */
open class UltrasonicAppWidgetProvider : AppWidgetProvider() {

    override fun onUpdate(
        context: Context,
        appWidgetManager: AppWidgetManager,
        appWidgetIds: IntArray
    ) {
        paint(context, appWidgetIds)
        restoreTrack(context)
    }

    override fun onAppWidgetOptionsChanged(
        context: Context?,
        appWidgetManager: AppWidgetManager?,
        appWidgetId: Int,
        newOptions: Bundle?
    ) {
        paint(context!!, intArrayOf(appWidgetId))
        restoreTrack(context)
    }

    override fun onDeleted(context: Context, appWidgetIds: IntArray) =
        WidgetStore.forget(context, appWidgetIds)

    companion object {
        private const val COVER_SAMPLE = 4
        private val state = MutableStateFlow(WidgetState())

        // Whether the song is known, from the player or from the saved queue.
        @Volatile
        private var trackKnown = false

        private val worker by lazy { Executors.newSingleThreadScheduledExecutor() }
        private val repaintWaits = AtomicBoolean()

        // A song that starts stops and plays again meanwhile: the widget shows how it ends.
        private const val REPAINT_MS = 250L

        // Decoding a cover is heavy: only once the player has glided to the song.
        private const val COLOUR_MS = 900L
        private const val SYNC_MS = 2_000L
        private const val SECOND_MS = 1_000L

        /** How many songs the Up next widget lists. */
        const val QUEUE_SHOWN = 20

        /** What the widgets show now, for a preview of one. */
        val now: WidgetState get() = state.value

        /** For what follows it, as the pull-down buttons do. */
        val states: StateFlow<WidgetState> = state

        /** Repaints the widgets soon, off the main thread and once for all changes until then. */
        private fun repaintSoon(context: Context, wait: Long = REPAINT_MS) {
            if (repaintWaits.getAndSet(true)) return
            worker.schedule({
                repaintWaits.set(false)
                try {
                    paint(context)
                } catch (all: Exception) {
                    Timber.w(all, "Widget: could not repaint")
                }
                WidgetPages.repaint(context)
            }, wait, TimeUnit.MILLISECONDS)
        }

        /**
         * Pushes the current track details to the widgets
         */
        fun notifyTrackChange(context: Context, currentSong: Track?) {
            trackKnown = true
            val hasCover = currentSong?.coverArt != null
            val before = state.value.track
            if (before?.album != currentSong?.album) WidgetShelves.playedOn()
            state.update {
                it.copy(
                    track = currentSong,
                    hearted = currentSong?.starred == true,
                    // The last cover's colour stays until this one's is read.
                    coverColor = it.coverColor.takeIf { hasCover },
                    lyric = null,
                    before = null,
                    after = null,
                    positionMs = 0,
                    durationMs = (currentSong?.duration ?: 0) * SECOND_MS
                )
            }
            // The widget won't update correctly if only the track or the state is updated
            repaintSoon(context)
            if (currentSong != null && hasCover) loadCoverColor(context, currentSong)
        }

        /**
         * Pushes the current player state to the widgets
         */
        fun notifyPlayerStateChange(context: Context, isPlaying: Boolean) =
            change(context) { it.copy(playing = isPlaying) }

        fun notifyHeart(context: Context, hearted: Boolean) =
            change(context) { it.copy(hearted = hearted) }

        fun notifyShuffle(context: Context, shuffled: Boolean) =
            change(context) { it.copy(shuffled = shuffled) }

        /** The line being sung and its neighbours; at once, or it would come late. */
        fun notifyLyric(context: Context, line: String?, before: String?, after: String?) =
            change(context, wait = 0) { it.copy(lyric = line, before = before, after = after) }

        fun notifyQueue(context: Context, songs: List<UpNext>) =
            change(context) { it.copy(upNext = songs) }

        /** Where the song is; only the Analog widget shows it. */
        fun notifyPosition(context: Context, positionMs: Long, durationMs: Long) {
            state.update { it.copy(positionMs = positionMs, durationMs = durationMs) }
            WidgetPages.repaint(context, setOf(WidgetKind.ANALOG))
        }

        private fun change(
            context: Context,
            wait: Long = REPAINT_MS,
            how: (WidgetState) -> WidgetState
        ) {
            val before = state.value
            state.update(how)
            if (state.value != before) repaintSoon(context, wait)
        }

        /** Keeps the syncing line up to date, until it is cancelled. */
        suspend fun followSync(context: Context) = SyncStatus.steps.conflate().collect { step ->
            val text = step?.let { textOf(context, it) }
            if (text == state.value.syncing) return@collect
            state.update { it.copy(syncing = text) }
            val seen =
                context.getSystemService(PowerManager::class.java)?.isInteractive != false
            // Its end counts even in the dark: nothing else would take the line away.
            if ((seen || text == null) && WidgetStore.any(context) { it.syncing }) {
                repaintSoon(context)
            }
            delay(SYNC_MS)
        }

        private fun textOf(context: Context, step: SyncStep): String {
            val label = context.getString(step.stage.label)
            return when {
                step.total > 0 ->
                    context.getString(R.string.sync_progress, label, step.done, step.total)

                step.done > 0 -> context.getString(R.string.sync_progress_open, label, step.done)

                else -> label
            }
        }

        /**
         * After a restart the player has not reported a song yet: shows the one from the saved
         * queue, which is also the one the play button resumes.
         */
        fun restoreTrack(context: Context) {
            if (trackKnown) return
            worker.execute {
                val saved = try {
                    PlaybackStateSerializer(context).deserializeNow()
                } catch (all: Exception) {
                    Timber.w(all, "Widget: could not read the saved queue")
                    null
                }
                val index = saved?.currentPlayingIndex ?: return@execute
                val song = saved.songs.getOrNull(index) ?: return@execute
                if (trackKnown) return@execute
                val rest = saved.songs.withIndex().drop(index).take(QUEUE_SHOWN)
                state.update { now ->
                    now.copy(upNext = rest.map { UpNext(it.index, it.value) })
                }
                notifyTrackChange(context, song)
            }
        }

        /** Reads the cover off the main thread, then repaints the widgets with its colour. */
        private fun loadCoverColor(context: Context, song: Track) {
            worker.schedule({
                // Someone skips on, or there is no widget to colour.
                if (state.value.track === song && coloursUsed(context)) {
                    val colour = try {
                        readCoverColor(context, song)
                    } catch (all: Exception) {
                        Timber.w(all, "Widget: could not read cover colour")
                        null
                    }
                    if (state.value.track === song) {
                        state.update { it.copy(coverColor = colour) }
                        paint(context)
                        WidgetPages.repaint(context)
                    }
                }
            }, COLOUR_MS, TimeUnit.MILLISECONDS)
        }

        private fun coloursUsed(context: Context) = WidgetKind.all(context).any { (_, id) ->
            WidgetStore.of(context, id).background != WidgetBackground.THEME
        }

        private fun readCoverColor(context: Context, song: Track): Int? {
            val uri = AlbumArtContentProvider.mapArtworkToContentProviderUri(song) ?: return null
            val options = BitmapFactory.Options().apply { inSampleSize = COVER_SAMPLE }
            val bitmap = context.contentResolver.openInputStream(uri)?.use {
                BitmapFactory.decodeStream(it, null, options)
            } ?: return null
            return CoverColor.dominant(bitmap).also { bitmap.recycle() }
        }

        private fun paint(context: Context, ids: IntArray = WidgetStore.ids(context)) {
            if (ids.isEmpty()) return
            val manager = AppWidgetManager.getInstance(context) ?: return
            val painter = WidgetPainter(context, state.value)
            ids.forEach {
                val options = manager.getAppWidgetOptions(it)
                manager.updateAppWidget(it, painter.paint(WidgetStore.of(context, it), options))
            }
        }

        /** Repaints the widgets after a change of theme, accent, cover colours or their choices. */
        fun refresh(context: Context) {
            paint(context)
            WidgetPages.repaint(context, anew = true)
            val now = state.value
            if (now.track != null && now.coverColor == null) loadCoverColor(context, now.track)
        }
    }
}
