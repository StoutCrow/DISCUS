/*
 * WidgetTaps.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import org.koin.core.component.KoinComponent
import org.koin.core.component.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QuickAction
import org.moire.ultrasonic.service.QuickActions
import org.moire.ultrasonic.util.DownloadUtil
import timber.log.Timber

/** What a tap on a widget starts, without Discus being opened. */
class WidgetTaps :
    BroadcastReceiver(),
    KoinComponent {
    private val actions: QuickActions by inject()
    private val playback: PlaybackRepository by inject()
    private val songs: DownloadUtil by inject()

    @Suppress("TooGenericExceptionCaught") // a tap that fails must not take the app down
    override fun onReceive(context: Context, intent: Intent) {
        val pending = goAsync()
        CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate).launch {
            try {
                handle(context, intent)
            } catch (error: Exception) {
                Timber.w(error, "Widget: a tap failed")
            } finally {
                pending.finish()
            }
        }
    }

    private suspend fun handle(context: Context, intent: Intent) {
        when (intent.action) {
            PLAY_PAGE -> playPage(intent)
            JUMP -> jump(intent)
            QUICK -> QuickAction.named(intent.getStringExtra(NAME))?.let { actions.run(it) }
            TAB -> pickTab(context, intent)
        }
    }

    private suspend fun playPage(intent: Intent) {
        val id = intent.getStringExtra(ID) ?: return
        val name = intent.getStringExtra(NAME)
        val album = !intent.getBooleanExtra(PLAYLIST, false)
        actions.play(R.string.radio_failed) {
            songs.getTracksFromServer(false, id, album, name, false)
        }
    }

    private suspend fun jump(intent: Intent) {
        val index = intent.getIntExtra(INDEX, -1)
        playback.readProgress() // connects, if the player was not up
        val queue = playback.snapshot.value.queueInPlayOrder
        // The queue may have changed since the widget was drawn.
        val song = queue.find { it.mediaItemIndex == index }
            ?.takeIf { it.mediaItem.mediaId == intent.getStringExtra(ID) } ?: return
        playback.seekTo(song.mediaItemIndex)
        playback.play()
    }

    private fun pickTab(context: Context, intent: Intent) {
        val widget = intent.getIntExtra(INDEX, -1)
        val tab = intent.getStringExtra(NAME) ?: return
        val now = WidgetStore.of(context, widget)
        val picked = now.more + (AlbumsPage.TAB to listOf(tab))
        WidgetStore.set(context, widget, now.copy(more = picked))
        WidgetPages.repaint(context, setOf(WidgetKind.ALBUMS))
    }

    companion object {
        const val PLAY_PAGE = "org.moire.ultrasonic.WIDGET_PLAY_PAGE"
        const val JUMP = "org.moire.ultrasonic.WIDGET_JUMP"
        const val QUICK = "org.moire.ultrasonic.WIDGET_QUICK"
        const val TAB = "org.moire.ultrasonic.WIDGET_TAB"
        const val ID = "widget.id"
        const val NAME = "widget.name"
        const val PLAYLIST = "widget.playlist"
        const val INDEX = "widget.index"
    }
}
