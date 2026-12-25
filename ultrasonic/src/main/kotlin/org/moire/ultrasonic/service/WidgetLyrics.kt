/*
 * WidgetLyrics.kt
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
import androidx.media3.common.Player
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider
import org.moire.ultrasonic.provider.WidgetStore
import org.moire.ultrasonic.util.toTrack

/**
 * Gives the widgets the line being sung. Works only while music plays, the screen is on and a
 * widget wants it; otherwise nothing runs and no lyrics are loaded.
 */
class WidgetLyrics(
    private val context: Context,
    private val scope: CoroutineScope,
    private val loader: LyricsLoader,
    private val player: () -> Player?
) {
    private var job: Job? = null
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
        context.unregisterReceiver(screen)
    }

    /** Another song, a pause, a jump, the screen: starts over, or rests. */
    fun changed() {
        job?.cancel()
        val player = player()?.takeIf { it.isPlaying } ?: return
        if (context.getSystemService(PowerManager::class.java)?.isInteractive == false) return
        if (!WidgetStore.any(context) { it.lyrics }) return
        val track = player.currentMediaItem?.toTrack() ?: return
        job = scope.launch(Dispatchers.Main) {
            val words = wordsOf(track)
            while (true) {
                val position = player.currentPosition
                val line = words.lineIndexAt(position)
                UltrasonicAppWidgetProvider.notifyLyric(context, textAt(words, line))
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

        /** A pause between two lines keeps its place, so the widget doesn't jump. */
        internal fun textAt(words: LyricsDoc, line: Int): String? =
            words.lines.getOrNull(line)?.text?.ifBlank { "\u266A" }
    }
}
