/*
 * QueueHandoff.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import android.os.SystemClock
import androidx.media3.common.Player
import java.util.UUID
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueReplacer
import org.moire.ultrasonic.util.CoroutinePatterns

/** Sends this phone's queue to a PC and pauses here once it plays there. */
class QueueSender(
    private val link: DeviceLink,
    private val playback: PlaybackRepository,
    private val tracks: HandoffTracks,
    dispatcher: CoroutineDispatcher = Dispatchers.Main,
    /** A phone that plays along with a PC stops that first. */
    private val leaveRoom: () -> Unit = {}
) : CoroutineScope by CoroutinePatterns.loggingScope(dispatcher) {
    enum class Outcome { SENT, SENT_SOME, NOTHING, NOT_FOUND, FAILED, NO_ANSWER }

    suspend fun send(deviceId: String): Outcome {
        val handoff = handoff() ?: return Outcome.NOTHING
        leaveRoom()
        val playing = playback.snapshot.value.currentMediaItem?.mediaId
        val answer = link.send(deviceId, handoff) ?: return Outcome.NO_ANSWER
        val result = withTimeoutOrNull(ANSWER_MS) { answer.await() }
        if (result == null) {
            link.cancel(deviceId, handoff.id)
            pauseIfLate(answer, playing)
            return Outcome.NO_ANSWER
        }
        if (result.ok) playback.pause()
        return when {
            result.ok -> if (result.skipped > 0) Outcome.SENT_SOME else Outcome.SENT
            result.reason == LinkMessage.SONG_NOT_FOUND -> Outcome.NOT_FOUND
            else -> Outcome.FAILED
        }
    }

    /** The PC had started when it was told not to. By then the user may play something else. */
    private fun pauseIfLate(answer: Deferred<LinkMessage.Result>, playing: String?) = launch {
        val result = withTimeoutOrNull(LATE_MS) { answer.await() }
        answer.cancel()
        val same = playback.snapshot.value.currentMediaItem?.mediaId == playing
        if (result?.ok == true && same) playback.pause()
    }

    private suspend fun handoff(): LinkMessage.Handoff? {
        val now = playback.snapshot.value
        val place = now.currentPlayOrderIndex
        if (place !in now.queueInPlayOrder.indices) return null
        val (songs, index) = HandoffRules.part(now.queueInPlayOrder, place)
        val described = withContext(Dispatchers.IO) { tracks.describe(songs.map { it.mediaItem }) }
        return LinkMessage.Handoff(
            id = UUID.randomUUID().toString(),
            songs = described,
            index = index,
            // Read last: describing a long queue takes a moment.
            positionMs = playback.readProgress().currentPositionMs.coerceAtLeast(0),
            playing = now.playWhenReady,
            repeat = HandoffRules.repeatOf(now.repeatMode)
        )
    }

    private companion object {
        const val ANSWER_MS = 15_000L
        const val LATE_MS = 30_000L
    }
}

/** Plays what a PC sends. The user has flicked it here, so it replaces the queue at once. */
class QueueReceiver(
    private val playback: PlaybackRepository,
    private val replacer: QueueReplacer,
    private val tracks: HandoffTracks,
    private val clock: () -> Long = SystemClock::elapsedRealtime
) : HandoffTaker {
    private val one = Mutex()
    private val done = LinkedHashMap<String, LinkMessage.Result?>()
    private val dropped = MutableStateFlow<Set<String>>(emptySet())

    override fun cancel(id: String) = dropped.update { it + id }

    override suspend fun take(handoff: LinkMessage.Handoff, from: String): LinkMessage.Result? {
        val arrived = clock()
        return one.withLock {
            // The same one again is answered again, not played again.
            if (handoff.id !in done) done[handoff.id] = start(handoff, from, arrived)
            dropped.update { it - handoff.id }
            done[handoff.id]
        }
    }

    private suspend fun start(
        handoff: LinkMessage.Handoff,
        from: String,
        arrived: Long
    ): LinkMessage.Result? {
        val found = withContext(Dispatchers.IO) { tracks.find(handoff) }
        val current = found[handoff.index]
            ?: return LinkMessage.Result(handoff.id, false, reason = LinkMessage.SONG_NOT_FOUND)
        if (handoff.id in dropped.value) return null
        val songs = found.filterNotNull()
        val late = if (handoff.playing) clock() - arrived else 0
        val start = QueueReplacer.Start(
            songs,
            found.take(handoff.index).count { it != null },
            HandoffRules.position(handoff.positionMs + late, current.duration),
            handoff.playing,
            HandoffRules.modeOf(handoff.repeat)
        )
        replacer.replace(start, from)
        if (!handoff.playing || plays(handoff.id, current.id)) {
            return LinkMessage.Result(handoff.id, true, found.size - songs.size)
        }
        playback.pause()
        replacer.undo()
        val cancelled = handoff.id in dropped.value
        return LinkMessage.Result(handoff.id, false, reason = LinkMessage.ERROR)
            .takeUnless { cancelled }
    }

    /** Waits for the sound. False when there is none in time, or the PC doesn't want it now. */
    private suspend fun plays(id: String, song: String): Boolean = withTimeoutOrNull(START_MS) {
        combine(playback.snapshot, dropped) { now, gone ->
            val here = now.isPlaying && now.currentMediaItem?.mediaId == song
            if (here) true else false.takeIf { id in gone }
        }.first { it != null }
    } ?: false

    private companion object {
        /** Less than the PC waits. */
        const val START_MS = 13_000L
    }
}

/** Pure. */
object HandoffRules {
    private const val END_MS = 1_000L
    private const val SECOND_MS = 1_000L

    /** Not more songs than one message may hold: then from the current one on. */
    fun <T> part(queue: List<T>, index: Int): Pair<List<T>, Int> =
        if (queue.size <= LinkMessage.MAX_SONGS) {
            queue to index
        } else {
            queue.drop(index).take(LinkMessage.MAX_SONGS) to 0
        }

    /** Inside the song, so that a late start does not skip it. */
    fun position(positionMs: Long, durationSec: Int?): Long {
        val end = durationSec?.takeIf { it > 0 }?.let { it * SECOND_MS - END_MS }
        return positionMs.coerceAtMost(end?.coerceAtLeast(0) ?: Long.MAX_VALUE)
    }

    fun repeatOf(mode: Int) = when (mode) {
        Player.REPEAT_MODE_ONE -> LinkMessage.Repeat.ONE
        Player.REPEAT_MODE_ALL -> LinkMessage.Repeat.ALL
        else -> LinkMessage.Repeat.OFF
    }

    fun modeOf(repeat: LinkMessage.Repeat) = when (repeat) {
        LinkMessage.Repeat.ONE -> Player.REPEAT_MODE_ONE
        LinkMessage.Repeat.ALL -> Player.REPEAT_MODE_ALL
        LinkMessage.Repeat.OFF -> Player.REPEAT_MODE_OFF
    }
}
