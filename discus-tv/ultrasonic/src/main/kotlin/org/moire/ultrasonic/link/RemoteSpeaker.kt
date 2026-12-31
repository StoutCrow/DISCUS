/*
 * RemoteSpeaker.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import android.content.Context
import android.media.AudioManager
import android.os.Build
import androidx.media3.common.MediaItem
import androidx.media3.common.Player
import java.util.concurrent.ConcurrentHashMap
import kotlin.math.roundToInt
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.PlaybackSnapshot

/** Volume control for a speaker, 0..100. */
interface SpeakerVolume {
    fun get(): Int
    fun set(level: Int)
}

/** Adjusts Android's media stream volume on behalf of [RemoteSpeaker]. */
class AudioManagerVolume(context: Context) : SpeakerVolume {
    private val audio = context.getSystemService(AudioManager::class.java)

    override fun get(): Int {
        val max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
        val min = minVolume()
        val span = (max - min).coerceAtLeast(1)
        val current = audio.getStreamVolume(AudioManager.STREAM_MUSIC)
        return ((current - min) * PERCENT / span.toDouble()).roundToInt().coerceIn(0, PERCENT)
    }

    override fun set(level: Int) {
        val max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
        val min = minVolume()
        val span = (max - min).coerceAtLeast(0)
        val target = min + ((level.coerceIn(0, PERCENT) / PERCENT.toDouble()) * span).roundToInt()
        audio.setStreamVolume(AudioManager.STREAM_MUSIC, target.coerceIn(min, max), 0)
    }

    private fun minVolume(): Int =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            audio.getStreamMinVolume(AudioManager.STREAM_MUSIC)
        } else {
            0
        }

    private companion object {
        const val PERCENT = 100
    }
}

/**
 * Handles incoming `remote-*` messages so Disctop or a paired phone can control this TV as a
 * speaker (play/pause/skip/seek/volume/shuffle/repeat/queue).
 */
class RemoteSpeaker(
    private val scope: CoroutineScope,
    private val playback: PlaybackRepository,
    private val volume: SpeakerVolume,
    private val describe: (List<MediaItem>) -> List<HandoffSong>,
    private val ioDispatcher: CoroutineDispatcher = Dispatchers.IO
) : RemoteGuest {
    private class Session(val pc: String, val id: String, var seq: Long = 0)

    private val senders = ConcurrentHashMap<String, (LinkMessage) -> Boolean>()
    private val openSessions = ConcurrentHashMap<String, Session>()
    private var stateJob: Job? = null
    private var periodicJob: Job? = null

    override fun joined(pc: String, send: (LinkMessage) -> Boolean) {
        senders[pc] = send
    }

    override fun left(pc: String) {
        senders.remove(pc)
        openSessions.remove(pc)
        stopWatchingIfIdle()
    }

    override fun hear(pc: String, message: LinkMessage) {
        scope.launch {
            when (message) {
                is LinkMessage.RemoteOpen -> {
                    val session = Session(pc, message.id)
                    openSessions[pc] = session
                    ensureWatching()
                    pushState(session)
                }

                is LinkMessage.RemoteClose -> {
                    if (openSessions[pc]?.id == message.id) {
                        openSessions.remove(pc)
                        stopWatchingIfIdle()
                    }
                }

                is LinkMessage.RemoteList -> sendQueue(pc, message)

                is LinkMessage.RemoteCover ->
                    senders[pc]?.invoke(LinkMessage.RemotePicture(message.id, message.cover))

                is LinkMessage.RemoteDo -> {
                    val done = handleDo(message)
                    senders[pc]?.invoke(done)
                    if (done.ok) pushAllStates()
                }

                else -> Unit
            }
        }
    }

    private fun ensureWatching() {
        if (stateJob?.isActive != true) {
            stateJob = scope.launch {
                playback.snapshot.collectLatest {
                    if (openSessions.isNotEmpty()) pushAllStates()
                }
            }
        }
        if (periodicJob?.isActive != true) {
            periodicJob = scope.launch {
                while (isActive && openSessions.isNotEmpty()) {
                    delay(STATE_INTERVAL_MS)
                    pushAllStates()
                }
            }
        }
    }

    private fun stopWatchingIfIdle() {
        if (openSessions.isNotEmpty()) return
        stateJob?.cancel()
        stateJob = null
        periodicJob?.cancel()
        periodicJob = null
    }

    private suspend fun sendQueue(pc: String, ask: LinkMessage.RemoteList) {
        val snap = playback.snapshot.value
        val entries = snap.queueInPlayOrder
        val total = entries.size
        val from = ask.from.coerceIn(0, total)
        val count = ask.count.coerceIn(0, LinkMessage.MAX_REMOTE_SONGS)
        val slice = entries.drop(from).take(count).map { it.mediaItem }
        val songs = if (slice.isEmpty()) {
            emptyList()
        } else {
            withContext(ioDispatcher) { describe(slice) }
        }
        senders[pc]?.invoke(
            LinkMessage.RemoteQueue(ask.id, queueIdOf(snap), total, from, songs)
        )
    }

    private suspend fun handleDo(ask: LinkMessage.RemoteDo): LinkMessage.RemoteDone {
        val snap = playback.snapshot.value
        return when (ask.action) {
            "play" -> if (snap.queueInPlayOrder.isEmpty()) {
                LinkMessage.RemoteDone(ask.id, false, LinkMessage.NOTHING)
            } else {
                playback.play()
                LinkMessage.RemoteDone(ask.id, true)
            }

            "pause" -> {
                playback.pause()
                LinkMessage.RemoteDone(ask.id, true)
            }

            "next" -> if (snap.queueInPlayOrder.isEmpty()) {
                LinkMessage.RemoteDone(ask.id, false, LinkMessage.NOTHING)
            } else {
                playback.seekToNext()
                LinkMessage.RemoteDone(ask.id, true)
            }

            "previous" -> if (snap.queueInPlayOrder.isEmpty()) {
                LinkMessage.RemoteDone(ask.id, false, LinkMessage.NOTHING)
            } else {
                playback.seekToPrevious()
                LinkMessage.RemoteDone(ask.id, true)
            }

            "seek" -> {
                val at = ask.positionMs
                    ?: return LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
                if (snap.queueInPlayOrder.isEmpty()) {
                    LinkMessage.RemoteDone(ask.id, false, LinkMessage.NOTHING)
                } else {
                    playback.seekTo(at.coerceAtLeast(0))
                    LinkMessage.RemoteDone(ask.id, true)
                }
            }

            "volume" -> {
                val level = ask.level?.takeIf { it in 0..MAX_VOLUME }
                    ?: return LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
                volume.set(level)
                LinkMessage.RemoteDone(ask.id, true)
            }

            "shuffle" -> {
                val on = ask.on
                    ?: return LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
                playback.setShuffleModeEnabled(on)
                LinkMessage.RemoteDone(ask.id, true)
            }

            "repeat" -> {
                val mode = when (ask.mode?.lowercase()) {
                    "off" -> Player.REPEAT_MODE_OFF
                    "all" -> Player.REPEAT_MODE_ALL
                    "one" -> Player.REPEAT_MODE_ONE
                    else -> return LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
                }
                playback.setRepeatMode(mode)
                LinkMessage.RemoteDone(ask.id, true)
            }

            "jump", "remove", "move" -> handleQueueDo(ask, snap)

            else -> LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
        }
    }

    private suspend fun handleQueueDo(
        ask: LinkMessage.RemoteDo,
        snap: PlaybackSnapshot
    ): LinkMessage.RemoteDone {
        val queue = ask.queue ?: return LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
        if (queue != queueIdOf(snap)) {
            return LinkMessage.RemoteDone(ask.id, false, LinkMessage.QUEUE_CHANGED)
        }
        val index = ask.index ?: return LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
        val entry = snap.queueInPlayOrder.getOrNull(index)
            ?: return LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
        when (ask.action) {
            "jump" -> {
                playback.seekTo(entry.mediaItemIndex, 0)
                playback.play()
            }

            "remove" -> playback.removeMediaItem(entry.mediaItemIndex)

            "move" -> {
                val to = ask.to ?: return LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
                if (to !in snap.queueInPlayOrder.indices) {
                    return LinkMessage.RemoteDone(ask.id, false, LinkMessage.ERROR)
                }
                playback.moveMediaItemInPlayOrder(index, to)
            }
        }
        return LinkMessage.RemoteDone(ask.id, true)
    }

    private suspend fun pushAllStates() {
        openSessions.values.toList().forEach { pushState(it) }
    }

    private suspend fun pushState(session: Session) {
        val send = senders[session.pc] ?: return
        val snap = playback.snapshot.value
        val progress = playback.readProgress()
        val current = snap.currentMediaItem
        val song = current?.let { withContext(ioDispatcher) { describe(listOf(it)).firstOrNull() } }
        val index = snap.currentPlayOrderIndex.takeIf { it in snap.queueInPlayOrder.indices } ?: -1
        val state = LinkMessage.RemoteState(
            id = session.id,
            seq = ++session.seq,
            kind = if (current == null) "nothing" else "song",
            song = song,
            playing = snap.playWhenReady,
            opening = snap.playbackState == Player.STATE_BUFFERING,
            problem = snap.playerError != null,
            positionMs = progress.currentPositionMs.coerceAtLeast(0),
            durationMs = progress.durationMs.coerceAtLeast(0),
            speed = snap.speed.toDouble(),
            volume = volume.get().coerceIn(0, MAX_VOLUME),
            shuffle = snap.shuffleModeEnabled,
            repeat = HandoffRules.repeatOf(snap.repeatMode),
            index = index,
            queue = queueIdOf(snap),
            total = snap.queueInPlayOrder.size,
            cover = current?.mediaId
        )
        send(state)
    }

    private fun queueIdOf(snap: PlaybackSnapshot): String =
        snap.queueInPlayOrder.joinToString(",") { it.mediaItem.mediaId }
            .hashCode().toUInt().toString(RADIX_HEX)

    private companion object {
        const val STATE_INTERVAL_MS = 5_000L
        const val MAX_VOLUME = 100
        const val RADIX_HEX = 16
    }
}
