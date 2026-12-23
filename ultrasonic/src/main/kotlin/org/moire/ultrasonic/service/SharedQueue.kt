/*
 * SharedQueue.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.os.SystemClock
import java.util.concurrent.TimeUnit
import kotlin.math.abs
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.BooleanSetting
import org.moire.ultrasonic.util.Constants
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.StringSetting
import timber.log.Timber

/** The queue as the server keeps it for all apps of a user, in the order it plays. */
data class ServerQueue(
    val tracks: List<Track>,
    val index: Int,
    val positionMs: Long,
    /** When it was left there, as the server writes it. */
    val changed: String,
    /** The app that left it. */
    val changedBy: String
)

/** The queue on this phone; [index] is the song that plays. */
data class PhoneQueue(val songs: List<Song>, val index: Int, val positionMs: Long) {
    data class Song(val id: String, val serverId: Int, val path: String?)
}

object QueueSharing {
    var on by BooleanSetting("share_queue", true)

    /** The [ServerQueue.changed] of the last one the user took or refused. */
    var answered by StringSetting("share_queue_answered")
}

/** What goes to the server and what is offered. Pure. */
object SharedQueueRules {
    private const val SAME_PLACE_MS = 5_000L

    data class Saved(val ids: List<String>, val index: Int, val positionMs: Long)

    /** [ids] has null for songs the server doesn't have. Null when nothing is left to save. */
    fun toSave(ids: List<String?>, index: Int, positionMs: Long): Saved? {
        val known = ids.filterNotNull()
        if (known.isEmpty()) return null
        val place = ids.take(index).count { it != null }
        val current = ids.getOrNull(index)
        // The song that plays is not on the server: go on with the one after it.
        val position = if (current == null) 0 else positionMs.coerceAtLeast(0)
        return Saved(known, place.coerceAtMost(known.lastIndex), position)
    }

    /** [loaded] is the server's id of the song on the phone, [positionMs] where it is. */
    fun isNews(queue: ServerQueue, answered: String, loaded: String?, positionMs: Long): Boolean {
        if (queue.changedBy == Constants.REST_CLIENT_ID || queue.changed == answered) return false
        val same = queue.tracks[queue.index].id == loaded
        return !same || abs(queue.positionMs - positionMs) > SAME_PLACE_MS
    }

    /** Leaves out the songs that can't play [here] now; null when none can. */
    fun playable(queue: ServerQueue, here: (Track) -> Track?): ServerQueue? {
        val tracks = queue.tracks.map(here)
        val kept = tracks.filterNotNull()
        if (kept.isEmpty()) return null
        val place = tracks.take(queue.index).count { it != null }
        return queue.copy(
            tracks = kept,
            index = place.coerceAtMost(kept.lastIndex),
            positionMs = if (tracks[queue.index] == null) 0 else queue.positionMs
        )
    }
}

/**
 * Leaves this phone's queue on the server for the user's other devices, and finds the one they
 * left. That one is only offered: it never replaces the queue here by itself.
 *
 * This talks to the chosen server also while the user browses offline, as stars and plays do.
 */
@OptIn(ExperimentalCoroutinesApi::class)
class SharedQueue(
    private val server: () -> Int,
    private val service: suspend (serverId: Int) -> MusicService,
    private val onServer: (path: String, serverId: Int) -> String?,
    /** The song in a form that plays now, or null. */
    private val here: (Track) -> Track?,
    private val on: () -> Boolean = QueueSharing::on,
    private val answered: () -> String = QueueSharing::answered,
    private val clock: () -> Long = SystemClock::elapsedRealtime,
    // One call at a time, so that an older queue never lands after a newer one.
    dispatcher: CoroutineDispatcher = Dispatchers.IO.limitedParallelism(1)
) : CoroutineScope by CoroutinePatterns.loggingScope(dispatcher) {
    private val mutableOffer = MutableStateFlow<ServerQueue?>(null)

    /** What another device left and the user has not answered yet. */
    val offer: StateFlow<ServerQueue?> = mutableOffer

    private val serverIds = HashMap<String, String?>()
    private var lastCall = Long.MIN_VALUE

    fun look(phone: PhoneQueue) = work { id -> lookNow(phone, id) }

    fun save(phone: PhoneQueue) = work { id ->
        // After a while another device may have left its queue: this one is about to replace it.
        if (lastCall == Long.MIN_VALUE || clock() - lastCall > LOOK_AGAIN_MS) lookNow(phone, id)
        val ids = phone.songs.map { idOf(it, id) }
        SharedQueueRules.toSave(ids, phone.index, phone.positionMs)?.let {
            service(id).savePlayQueue(it.ids, it.index, it.positionMs)
            lastCall = clock()
        }
    }

    /** The user took it or doesn't want it. */
    fun answer(queue: ServerQueue) {
        QueueSharing.answered = queue.changed
        mutableOffer.compareAndSet(queue, null)
    }

    private suspend fun lookNow(phone: PhoneQueue, serverId: Int) {
        val queue = service(serverId).getPlayQueue()
        lastCall = clock()
        val loaded = phone.songs.getOrNull(phone.index)?.let { idOf(it, serverId) }
        mutableOffer.value = queue
            ?.takeIf { SharedQueueRules.isNews(it, answered(), loaded, phone.positionMs) }
            ?.let { SharedQueueRules.playable(it, here) }
    }

    @Suppress("TooGenericExceptionCaught") // Without the server there is just nothing to share
    private fun work(block: suspend (serverId: Int) -> Unit) = launch {
        val id = server()
        if (!on() || id < 1) return@launch
        try {
            block(id)
        } catch (e: Exception) {
            Timber.i("The queue was not shared: %s", e.javaClass.simpleName)
        }
    }

    private fun idOf(song: PhoneQueue.Song, serverId: Int): String? = when {
        isSdTrackId(song.id) -> song.path?.let { path ->
            serverIds.getOrPut("$serverId $path") { onServer(path, serverId) }
        }

        song.serverId < 1 || song.serverId == serverId -> song.id

        else -> null
    }

    private companion object {
        val LOOK_AGAIN_MS = TimeUnit.MINUTES.toMillis(5)
    }
}
