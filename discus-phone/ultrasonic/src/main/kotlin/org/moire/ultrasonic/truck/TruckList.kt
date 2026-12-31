/*
 * TruckList.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.truck

import java.io.IOException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.DownloadState
import org.moire.ultrasonic.service.HistoryFolder
import timber.log.Timber

/** The songs of a playlist or an album as the server has them now. */
fun interface TruckServer {
    sealed interface Answer {
        data class Songs(val name: String?, val tracks: List<Track>) : Answer

        /** The server says that it does not exist. */
        data object Missing : Answer

        data object Refused : Answer

        data object None : Answer
    }

    suspend fun songs(pick: TruckPick, server: Int): Answer
}

/** What the truck list needs of the phone. Songs are those of one server. */
interface TruckPhone {
    /** How large the download is; null when it isn't here. */
    fun size(song: String, server: Int): Long?

    /** It plays without a network, whoever put it here. */
    fun has(track: Track): Boolean
    fun estimate(track: Track): Long
    fun free(): Long
    fun isOnWifi(): Boolean

    /** The song that is in the player. */
    fun playing(): String?

    suspend fun fetch(track: Track, server: Int): DownloadState
    suspend fun drop(song: String, server: Int)
}

/**
 * Downloads what was picked on a PC and reports how it is doing, by the rules of docs/truck-list.md
 * in Discus Desktop.
 */
class TruckList(
    private val store: TruckStore,
    private val server: TruckServer,
    private val phone: TruckPhone,
    private val folder: () -> HistoryFolder?,
    private val device: DiscDevice,
    private val now: () -> Long = System::currentTimeMillis
) {
    enum class State(val word: String) {
        IDLE("idle"),
        DOWNLOADING("downloading"),
        WAITING("waitingForWifi"),
        FULL("full"),
        NO_SERVER("noServer"),
        SIGNED_OUT("signedOut"),
        OFF("off")
    }

    private class Failed(val track: Track, val reason: String)

    /** One check. */
    private inner class Check(val deadline: Long) {
        val failed = LinkedHashMap<String, Failed>()
        val startedAt = now()
        var needs = 0L
        var saidAt = 0L
        var failures = 0
    }

    private val running = Mutex()

    /** Reads the disk: call it off the main thread. */
    fun bytes(): Long = store.held().sumOf { phone.size(it, store.server) ?: 0 }

    fun items(): List<Pair<TruckItem, Int>> =
        store.items().filter { !it.removed }.map { it to ready(it) }

    /** The user downloads, pins or unpins [tracks]: from now on they are theirs. */
    fun onKeptByHand(tracks: List<Track>) = store.release(tracks.map { it.id })

    fun onDeletedByHand(tracks: List<Track>) = store.refuse(tracks.map { it.id })

    /** Ends it: the songs it downloaded go, or stay as the user's own. */
    suspend fun end(keepSongs: Boolean) = withContext(Dispatchers.IO) {
        running.withLock {
            val held = store.held()
            store.release(held)
            if (!keepSongs) held.forEach { phone.drop(it, store.server) }
            store.use(0)
        }
    }

    /** [DOWNLOADING][State.DOWNLOADING] when the time was up before it was done; null without picks. */
    suspend fun check(serverId: Int, deadline: Long): State? = withContext(Dispatchers.IO) {
        running.withLock {
            readPicks()
            if (store.picks().isEmpty() && store.items().isEmpty()) return@withLock null
            val check = Check(deadline)
            if (!TruckSettings.on) return@withLock State.OFF.also { say(it, check) }
            if (store.server == 0 && serverId > 0) store.use(serverId)
            // What is gone from the disk is no longer held.
            store.release(store.held().filter { phone.size(it, store.server) == null })
            work(check).also { say(it, check) }
        }
    }

    private suspend fun work(check: Check): State {
        val picks = store.picks()
        val gone = picks.filter { it.removed }.mapTo(HashSet()) { it.key }
        store.items().filter { it.key in gone }.forEach { store.put(it.copy(removed = true)) }
        takeOff()
        if (store.server == 0) return State.SIGNED_OUT
        val (missing, trouble) = ask(picks.filter { !it.removed })
        takeOff()
        return if (missing.isEmpty()) trouble ?: State.IDLE else download(missing, check)
    }

    private fun readPicks() {
        try {
            val shared = folder() ?: return
            shared.files().filter { TruckPicks.isOne(it.name) }.forEach { file ->
                val text = shared.read(file.name)
                if (TruckPicks.read(text) != null) store.keepFile(file.name, text)
            }
        } catch (e: IOException) {
            Timber.i("No truck list to read: %s", e.javaClass.simpleName)
        }
    }

    /** Deletes what it downloaded and no pick needs any more, but for the song that is playing. */
    private suspend fun takeOff() {
        val items = store.items()
        val needed = items.filter { !it.removed }.flatMapTo(HashSet()) { it.songs }
        val playing = phone.playing()
        val spare = store.held() - needed
        spare.filter { it != playing }.forEach {
            store.release(listOf(it))
            phone.drop(it, store.server)
        }
        val left = store.held() - needed
        val done = items.filter { item -> item.removed && item.songs.none { it in left } }
        store.forget(done.map { it.key })
    }

    /** What has to be downloaded, in the order of the picks, and what went wrong. */
    private suspend fun ask(picks: List<TruckPick>): Pair<List<Track>, State?> {
        val missing = LinkedHashMap<String, Track>()
        var trouble: State? = null
        for (pick in picks) {
            val old = store.items().find { it.key == pick.key }
                ?.takeIf { it.changedAt == pick.changedAt && !it.removed }
                // Picked again: then all of it is fetched.
                ?: known(pick)
            // One that does not answer is not asked for every pick.
            val answer = if (trouble == null) {
                server.songs(pick, store.server)
            } else {
                TruckServer.Answer.None
            }
            when (answer) {
                is TruckServer.Answer.Songs -> take(old, pick, answer).forEach {
                    missing[it.id] = it
                }

                TruckServer.Answer.Missing -> store.put(old.copy(notFound = true))

                TruckServer.Answer.Refused -> trouble = State.SIGNED_OUT

                TruckServer.Answer.None -> trouble = trouble ?: State.NO_SERVER
            }
            if (trouble != null) store.put(old)
        }
        return missing.values.toList() to trouble
    }

    private fun known(pick: TruckPick): TruckItem {
        val before = store.items().find { it.key == pick.key }
        return (before ?: TruckItem(pick.kind, pick.id, pick.name, pick.artist))
            .copy(changedAt = pick.changedAt, refused = emptySet(), removed = false)
    }

    /** Remembers the songs of the pick and gives those that aren't here. */
    private fun take(
        old: TruckItem,
        pick: TruckPick,
        answer: TruckServer.Answer.Songs
    ): List<Track> {
        val tracks = answer.tracks.distinctBy { it.id }
        val ids = tracks.map { it.id }
        val held = store.held()
        val here = tracks.filter { it.id in held || phone.has(it) }.mapTo(HashSet()) { it.id }
        val item = old.copy(
            name = answer.name ?: pick.name,
            artist = pick.artist,
            songs = ids,
            own = here - held,
            // One that the user downloaded again by hand is wanted again.
            refused = old.refused.filter { it in ids && it !in here }.toSet(),
            readAt = now(),
            notFound = false
        )
        store.put(item)
        return tracks.filter { it.id !in here && it.id !in item.refused }
    }

    private suspend fun download(missing: List<Track>, check: Check): State {
        missing.forEachIndexed { i, track ->
            val stop = obstacle(missing.drop(i), check) ?: fetch(track, check)
            if (stop != null) return stop
        }
        return State.IDLE
    }

    private fun obstacle(rest: List<Track>, check: Check): State? {
        val spare = phone.free() - RESERVE
        return when {
            !TruckSettings.on -> State.OFF

            !phone.isOnWifi() -> State.WAITING

            phone.estimate(rest.first()) > spare -> {
                check.needs = maxOf(rest.sumOf(phone::estimate) - spare, 0)
                State.FULL
            }

            now() > check.deadline -> State.DOWNLOADING

            else -> null
        }
    }

    private suspend fun fetch(track: Track, check: Check): State? {
        if (now() - check.saidAt >= SAY_EVERY_MS) say(State.DOWNLOADING, check)
        // Before it is fetched: were the app killed in between, nobody would know whose it is.
        store.hold(track.id)
        val state = phone.fetch(track, store.server)
        if (state == DownloadState.PINNED) {
            check.failures = 0
            return null
        }
        store.release(listOf(track.id))
        if (state != DownloadState.FAILED) return null
        if (!phone.isOnWifi()) return State.WAITING
        check.failed[track.id] = Failed(track, "other")
        check.failures++
        return if (check.failures % FAILURES_TO_ASK == 0) serverTrouble() else null
    }

    /** After some failures: is it the songs, or does the server not answer any more? */
    private suspend fun serverTrouble(): State? {
        val pick = store.picks().firstOrNull { !it.removed } ?: return null
        return when (server.songs(pick, store.server)) {
            TruckServer.Answer.None -> State.NO_SERVER
            TruckServer.Answer.Refused -> State.SIGNED_OUT
            else -> null
        }
    }

    private fun ready(item: TruckItem): Int =
        item.songs.count { it in item.own || phone.size(it, store.server) != null }

    private fun say(state: State, check: Check) {
        check.saidAt = now()
        val held = store.held().associateWith { phone.size(it, store.server) ?: 0 }
        val items = store.items().map { item -> status(item, held, check) }
        val json = JSONObject().put("type", "discus-truck-status").put("version", 1)
            .put("device", device.id()).put("name", device.name)
            .put("checkedAt", check.startedAt).put("state", state.word)
            .put("totalBytes", held.values.sum()).put("freeBytes", phone.free())
            .put("items", JSONArray(items))
        if (state == State.FULL) json.put("needBytes", check.needs)
        try {
            folder()?.replace("status-${device.id()}.json", json.toString())
        } catch (e: IOException) {
            Timber.w("The truck list could not report: %s", e.javaClass.simpleName)
        }
    }

    private fun status(item: TruckItem, held: Map<String, Long>, check: Check): JSONObject {
        val json = JSONObject().put("kind", item.kind).put("id", item.id).put("name", item.name)
            .putOpt("artist", item.artist).put("changedAt", item.changedAt)
            .put("songs", item.songs.size).put("ready", ready(item))
            .put("bytes", item.songs.sumOf { held[it] ?: 0 })
        if (item.readAt > 0) json.put("readAt", item.readAt)
        if (item.notFound) json.put("notFound", true)
        if (item.refused.isNotEmpty()) json.put("skippedCount", item.refused.size)
        val failed = item.songs.mapNotNull { check.failed[it] }
        if (failed.isNotEmpty()) {
            val told = failed.take(MOST_FAILED).map {
                JSONObject().putOpt("title", it.track.title).putOpt("artist", it.track.artist)
                    .put("reason", it.reason)
            }
            json.put("failedCount", failed.size).put("failed", JSONArray(told))
        }
        return json
    }

    private companion object {
        /** Room that is left on the phone for everything else. */
        const val RESERVE = 1_000_000_000L
        const val SAY_EVERY_MS = 60_000L
        const val FAILURES_TO_ASK = 3
        const val MOST_FAILED = 20
    }
}
