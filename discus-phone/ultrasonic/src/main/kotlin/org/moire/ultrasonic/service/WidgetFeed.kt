/*
 * WidgetFeed.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.PowerManager
import androidx.media3.common.C
import androidx.media3.common.Player
import androidx.media3.common.Timeline
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.lyrics.LyricsDelay
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider
import org.moire.ultrasonic.provider.UpNext
import org.moire.ultrasonic.provider.WidgetKind
import org.moire.ultrasonic.provider.WidgetStore
import org.moire.ultrasonic.util.toTrack

/**
 * Gives the widgets what changes as the music plays: the queue, the place in the song and the line
 * being sung. The last two only while music plays, the screen is on and a widget wants them;
 * otherwise nothing runs and no lyrics are loaded.
 */
class WidgetFeed(
    private val context: Context,
    private val scope: CoroutineScope,
    private val loader: LyricsLoader,
    private val player: () -> Player?
) {
    private var job: Job? = null
    private var clock: Job? = null
    private var known: Pair<String, LyricsDoc>? = null

    private val screen = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) = changed()
    }

    fun start() {
        val filter = IntentFilter(Intent.ACTION_SCREEN_ON)
        filter.addAction(Intent.ACTION_SCREEN_OFF)
        context.registerReceiver(screen, filter)
        scope.launch(Dispatchers.Main) { WidgetStore.changes.collect { changed() } }
    }

    fun stop() {
        job?.cancel()
        clock?.cancel()
        context.unregisterReceiver(screen)
    }

    /** Songs were added, moved or taken away, or shuffle was switched. */
    fun queueChanged() {
        val player = player() ?: return
        if (WidgetKind.QUEUE.ids(context).isEmpty()) return
        UltrasonicAppWidgetProvider.notifyQueue(context, upNext(player))
    }

    private fun followPlace(player: Player) {
        clock?.cancel()
        if (WidgetKind.ANALOG.ids(context).isEmpty()) return
        clock = scope.launch(Dispatchers.Main) {
            // The song's own change is drawn first.
            delay(SETTLE_MS)
            do {
                val length = player.duration.takeIf { it > 0 } ?: 0
                UltrasonicAppWidgetProvider.notifyPosition(context, player.currentPosition, length)
                delay(STEP_MS)
            } while (player.isPlaying)
        }
    }

    /** Another song, a pause, a jump, the screen: starts over, or rests. */
    fun changed() {
        job?.cancel()
        clock?.cancel()
        queueChanged()
        if (context.getSystemService(PowerManager::class.java)?.isInteractive == false) return
        player()?.let(::followPlace)
        val player = player()?.takeIf { it.isPlaying } ?: return
        val wanted = WidgetKind.LYRICS.ids(context).isNotEmpty() ||
            WidgetStore.any(context) { it.lyrics }
        if (!wanted) return
        val track = player.currentMediaItem?.toTrack() ?: return
        job = scope.launch(Dispatchers.Main) {
            val words = wordsOf(track)
            while (true) {
                val position = LyricsDelay.heard(player.currentPosition)
                val line = words.lineIndexAt(position)
                UltrasonicAppWidgetProvider.notifyLyric(
                    context,
                    textAt(words, line),
                    textAt(words, line - 1),
                    textAt(words, line + 1)
                )
                val next = words.lines.getOrNull(line + 1)?.takeIf { words.synced } ?: break
                delay((next.timeMs - position).coerceIn(SOON_MS, CHECK_MS))
            }
        }
    }

    private suspend fun wordsOf(track: Track): LyricsDoc {
        known?.takeIf { it.first == track.id }?.let { return it.second }
        // Not for songs that are skipped.
        delay(SETTLE_MS)
        return loader.load(track).also { known = track.id to it }
    }

    companion object {
        private const val SETTLE_MS = 900L
        private const val SOON_MS = 100L
        private const val CHECK_MS = 2_000L
        private const val STEP_MS = 5_000L

        /** The song now and those after it, in the order they play. */
        internal fun upNext(player: Player): List<UpNext> {
            val songs = player.currentTimeline
            if (songs.isEmpty) return emptyList()
            val window = Timeline.Window()
            return generateSequence(player.currentMediaItemIndex) { index ->
                songs.getNextWindowIndex(index, Player.REPEAT_MODE_OFF, player.shuffleModeEnabled)
                    .takeIf { it != C.INDEX_UNSET }
            }.take(UltrasonicAppWidgetProvider.QUEUE_SHOWN).map { index ->
                UpNext(index, songs.getWindow(index, window).mediaItem.toTrack())
            }.toList()
        }

        /** A pause between two lines keeps its place, so the widget doesn't jump. */
        internal fun textAt(words: LyricsDoc, line: Int): String? =
            words.lines.getOrNull(line)?.text?.ifBlank { "\u266A" }
    }
}
