/*
 * PlayerDeck.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import androidx.media3.common.Player
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueReplacer
import org.moire.ultrasonic.util.toMediaItem

/** This app's player, for [RoomFollower]. */
class PlayerDeck(
    private val playback: PlaybackRepository,
    private val replacer: QueueReplacer,
    private val tracks: HandoffTracks
) : RoomDeck {
    private var first: String? = null
    private var second: String? = null
    private var replaced = false

    private val current get() = playback.snapshot.value.currentMediaItem?.mediaId

    override val playing get() = playback.snapshot.value.playWhenReady
    override val onNext get() = second != null && second != first && current == second

    // The player tells of a new queue a moment later: what was there before is not "something else".
    private var arrived = false
    override val ours: Boolean
        get() {
            val mine = current == first || current == second
            if (mine) arrived = true
            return mine || !arrived
        }

    override suspend fun load(song: HandoffSong, next: HandoffSong?): Boolean {
        val found = find(listOfNotNull(song, next))
        val one = found.firstOrNull() ?: return false
        val two = found.getOrNull(1)
        val list = listOfNotNull(one, two)
        arrived = false
        if (!replaced) {
            val start = QueueReplacer.Start(list, 0, 0, false, Player.REPEAT_MODE_OFF)
            replacer.replace(start, FROM)
            replaced = true
        } else {
            playback.setMediaItems(list.map { it.toMediaItem() }, 0, 0)
            playback.prepare()
        }
        first = list[0].toMediaItem().mediaId
        second = two?.toMediaItem()?.mediaId
        return true
    }

    override suspend fun follow(next: HandoffSong?) {
        val index = playback.snapshot.value.currentMediaItemIndex
        val after = playback.snapshot.value.queueInPlayOrder.size - index - 1
        repeat(after.coerceAtLeast(0)) { playback.removeMediaItem(index + 1) }
        repeat(index.coerceAtLeast(0)) { playback.removeMediaItem(0) }
        first = current
        val two = next?.let { find(listOf(it)).firstOrNull() }?.toMediaItem()
        second = two?.mediaId
        two?.let { playback.addMediaItems(listOf(it)) }
    }

    private suspend fun find(songs: List<HandoffSong>): List<Track?> {
        val asked = LinkMessage.Handoff("", songs, 0, 0, false, LinkMessage.Repeat.OFF)
        return withContext(Dispatchers.IO) { tracks.find(asked) }
    }

    override suspend fun positionMs() = playback.readProgress().currentPositionMs
    override suspend fun seek(positionMs: Long) = playback.seekTo(positionMs)
    override suspend fun play() = playback.play()
    override suspend fun pause() = playback.pause()

    override suspend fun speed(speed: Float) {
        if (playback.snapshot.value.speed != speed) playback.setSpeed(speed)
    }

    override suspend fun restore() {
        if (replaced) replacer.undo(paused = true)
        replaced = false
        first = null
        second = null
    }

    private companion object {
        const val FROM = "Disctop"
    }
}
