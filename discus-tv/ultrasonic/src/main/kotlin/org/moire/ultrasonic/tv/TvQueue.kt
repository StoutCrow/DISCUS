/*
 * TvQueue.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.View
import android.widget.TextView
import androidx.core.view.doOnNextLayout
import androidx.core.view.isVisible
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import java.util.Locale
import kotlinx.coroutines.flow.distinctUntilChangedBy
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.PlaybackSnapshot
import org.moire.ultrasonic.util.ReleaseLabels
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.toTrack

/** What plays, in order. OK jumps to a song; holding OK moves it or takes it out. */
class TvQueue(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_grid)
    private val items: RecyclerView = view.findViewById(R.id.tv_items)
    private val note: TextView = view.findViewById(R.id.tv_note)
    private val rows = LinearLayoutManager(host)
    private var now = host.playback.snapshot.value

    /** The row the remote goes to when the list is drawn again. */
    private var goal = now.currentPlayOrderIndex.coerceAtLeast(0)

    private val list = TvList<Int>(R.layout.tv_song) { row, position, _ -> bind(row, position) }

    override fun start() {
        view.findViewById<TextView>(R.id.tv_title).setText(R.string.tv_queue)
        items.layoutManager = rows
        items.adapter = list
        note.setText(R.string.tv_queue_empty)
        scope.launch {
            host.playback.snapshot
                .distinctUntilChangedBy { state ->
                    state.currentPlayOrderIndex to
                        state.queueInPlayOrder.map { it.mediaItem.mediaId }
                }
                .collect(::show)
        }
    }

    private fun show(state: PlaybackSnapshot) {
        now = state
        val count = state.queueInPlayOrder.size
        note.isVisible = count == 0
        list.show((0 until count).toList())
        if (count == 0) return
        goal = goal.coerceIn(0, count - 1)
        rows.scrollToPositionWithOffset(goal, items.height / 3)
        items.doOnNextLayout { rows.findViewByPosition(goal)?.requestFocus() }
    }

    private fun bind(row: View, position: Int) {
        val entry = now.queueInPlayOrder[position]
        val data = entry.mediaItem.mediaMetadata
        val current = entry.mediaItemIndex == now.currentMediaItemIndex
        val track = entry.mediaItem.toTrack()
        songArt(row, track)
        row.findViewById<TextView>(R.id.tv_song_number).text =
            if (current) "\u25B6" else String.format(Locale.getDefault(), "%d", position + 1)
        row.findViewById<TextView>(R.id.tv_song_title).text = data.title
        row.findViewById<TextView>(R.id.tv_song_artist).text =
            listOfNotNull(
                ReleaseLabels.text(ReleaseLabels.of(track)),
                SongText.artists(data.artist?.toString()),
                track.album
            )
                .filter { it.isNotBlank() }.joinToString(" \u00B7 ")
        row.findViewById<TextView>(R.id.tv_song_time).text =
            track.duration?.let { clock(it * MS) }.orEmpty()
        row.setOnClickListener {
            scope.launch {
                host.playback.seekTo(entry.mediaItemIndex)
                host.playback.play()
                host.pop()
            }
        }
        row.setOnLongClickListener {
            edit(position)
            true
        }
    }

    private fun edit(position: Int) {
        val queue = now.queueInPlayOrder
        val entry = queue.getOrNull(position) ?: return
        val playing = now.currentPlayOrderIndex
        val actions = ArrayList<Pair<String, () -> Unit>>()
        fun add(label: Int, act: suspend () -> Unit) {
            actions += text(label) to { scope.launch { act() } }
        }

        fun move(to: Int): suspend () -> Unit = {
            goal = to
            host.playback.moveMediaItemInPlayOrder(position, to)
        }
        if (position > 0) add(R.string.tv_queue_up, move(position - 1))
        if (position < queue.lastIndex) add(R.string.tv_queue_down, move(position + 1))
        val next = if (position < playing) playing else playing + 1
        if (position != playing && position != next) add(R.string.tv_play_next, move(next))
        add(R.string.tv_queue_remove) {
            goal = position
            host.playback.removeMediaItem(entry.mediaItemIndex)
        }
        if (playing < queue.lastIndex) {
            add(R.string.tv_queue_clear) {
                goal = playing
                // From the back, so that the places of the others stay right.
                queue.drop(playing + 1).map { it.mediaItemIndex }.sortedDescending()
                    .forEach { host.playback.removeMediaItem(it) }
            }
        }
        actions += text(R.string.tv_more) to { songMenu(entry.mediaItem.toTrack()) }
        menu(entry.mediaItem.mediaMetadata.title?.toString(), actions)
    }
}
