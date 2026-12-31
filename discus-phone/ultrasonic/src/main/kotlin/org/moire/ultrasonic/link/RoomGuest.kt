/*
 * RoomGuest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import org.json.JSONObject
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.CoroutinePatterns

/** The connection with the PCs, as a room needs it. */
interface RoomLine {
    class Said(val device: String, val json: JSONObject, val heardAt: Double)

    val rooms: Flow<Said>

    /** The PCs that are connected, with their names. */
    val here: Flow<Map<String, String>>

    fun sendRoom(device: String, json: JSONObject): Boolean

    /** Keeps the connection while the app is not on the screen. */
    fun hold(on: Boolean)
}

/**
 * Plays along with a PC, by the rules of Disctop's docs/rooms.md: the PC leads, and this phone
 * works out where in the song it should be. It has a player of its own, so nothing here is
 * counted as played or saved as the phone's queue. For the main thread.
 */
class RoomGuest(
    private val line: RoomLine,
    private val own: Own,
    private val now: () -> Double,
    dispatcher: CoroutineDispatcher = Dispatchers.Main
) : CoroutineScope by CoroutinePatterns.loggingScope(dispatcher) {
    /** What this phone brings: [find] gives null for each song that it can't play. */
    class Own(
        val pause: suspend () -> Unit,
        val isPlaying: Flow<Boolean>,
        val find: suspend (List<HandoffSong>) -> List<Track?>,
        /** Told when something else takes the sound: a call that lasts, or headphones pulled out. */
        val sound: (onTaken: () -> Unit) -> RoomSound,
        /** False when Android doesn't let it play now. */
        val open: () -> Boolean
    )

    enum class State(val word: String) {
        WAITING("waiting"),
        PLAYING("playing"),
        PAUSED("paused"),
        NO_SONG("no-song"),
        ERROR("error")
    }

    data class View(
        val pc: String,
        val play: RoomPlay,
        val state: State,
        val track: Track?,
        val isConnected: Boolean
    )

    private val mutableView = MutableStateFlow<View?>(null)

    /** The room this phone is in. */
    val view: StateFlow<View?> = mutableView

    /** Rooms the user left here, until their PC knows. */
    private val left = LinkedHashMap<String, String>()
    private var room: Room? = null
    private var isStarted = false

    fun start() {
        if (isStarted) return
        isStarted = true
        launch { line.rooms.collect(::hear) }
        launch {
            line.here.collect { here ->
                left.filterValues { it in here }.forEach { (id, device) -> sayLeft(device, id) }
            }
        }
        // Whoever starts a song here wants to hear that one.
        launch { own.isPlaying.distinctUntilChanged().collect { if (it) room?.onOwnMusic() } }
    }

    private fun hear(said: RoomLine.Said) {
        val json = said.json
        val id = json.optString("id")
        when (json.optString("type")) {
            "clock" -> room?.takeIf { it.device == said.device }?.hearClock(json, said.heardAt)

            "room-play" -> RoomPlay.of(json)?.let { hearPlay(said.device, it) }

            "room-end" -> {
                left.remove(id)
                room?.takeIf { it.play.id == id }?.end()
            }
        }
    }

    private fun hearPlay(device: String, play: RoomPlay) {
        // Said before the PC knew that this phone left.
        if (play.id in left) return
        val here = room
        if (here != null && here.play.id == play.id && here.device == device) {
            here.hearPlay(play)
        } else {
            // Another PC takes over: the first one has to know.
            if (here?.device == device) here.end() else leave()
            if (own.open()) {
                room = Room(device, play).also {
                    it.begin()
                }
            } else {
                sayError(device, play)
            }
        }
    }

    private fun sayError(device: String, play: RoomPlay) {
        line.sendRoom(device, state(play, State.ERROR.word, null))
    }

    private fun sayLeft(device: String, id: String) {
        val json = message("room-state", id).put("state", "left")
        line.sendRoom(device, json)
    }

    fun leave() {
        val here = room ?: return
        left[here.play.id] = here.device
        sayLeft(here.device, here.play.id)
        here.end()
    }

    /** The PC does it, and says so to all rooms. */
    fun press(action: String, positionMs: Long? = null) {
        val here = room ?: return
        val json = message("room-do", here.play.id).put("action", action)
        line.sendRoom(here.device, json.putOpt("positionMs", positionMs))
    }

    /** Where the song is heard now. */
    fun positionMs(): Long? = room?.should()?.toLong()?.coerceAtLeast(0)

    private fun message(type: String, id: String) = JSONObject().put("type", type).put("id", id)

    private fun state(play: RoomPlay, word: String, off: Double?) =
        message("room-state", play.id).put("seq", play.seq).put("state", word)
            .putOpt("offMs", off?.toInt())

    private inner class Room(val device: String, var play: RoomPlay) {
        private val clock = RoomClock()
        private val sound = own.sound { leave() }
        private val pace = RoomPace(sound)
        private val found = HashMap<HandoffSong, Track?>()
        private val wake = Channel<Unit>(Channel.CONFLATED)
        private val jobs = Job(coroutineContext[Job])
        private var finding: Job? = null
        private var name = ""
        private var isConnected = true

        /** The connection has been gone too long to go on playing. */
        private var isLost = false
        private var isReady = false
        private var heardAt = now()
        private var saidAt = Double.NEGATIVE_INFINITY
        private var said: State? = null

        fun begin() {
            line.hold(true)
            find()
            show(State.WAITING)
            launch(jobs) { keepClock() }
            launch(jobs) {
                own.pause()
                withTimeoutOrNull(PAUSE_MS) { own.isPlaying.first { !it } }
                isReady = true
                while (true) {
                    if (isConnected && now() - heardAt > SILENT_MS) {
                        end()
                        break
                    }
                    report(step())
                    withTimeoutOrNull(if (pace.hurried) SOON_MS else LOOK_MS) { wake.receive() }
                }
            }
        }

        fun onOwnMusic() {
            if (isReady) leave()
        }

        fun end() {
            if (room === this) room = null
            jobs.cancel()
            sound.close()
            line.hold(false)
            mutableView.value = null
        }

        private suspend fun keepClock() {
            line.here.map { it[device] }.distinctUntilChanged().collectLatest { pc ->
                isConnected = pc != null
                if (pc == null) {
                    delay(LOST_MS)
                    isLost = true
                    wake.trySend(Unit)
                    delay(GIVE_UP_MS)
                    end()
                } else {
                    name = pc
                    isLost = false
                    heardAt = now()
                    clock.forget()
                    repeat(ASKS) {
                        ask()
                        delay(ASK_MS)
                    }
                    while (true) {
                        delay(ASK_AGAIN_MS)
                        ask()
                    }
                }
            }
        }

        private fun ask() {
            line.sendRoom(device, message("clock", "c").put("t0", now()))
        }

        fun hearClock(json: JSONObject, at: Double) = clock.hear(
            json.optDouble("t0"),
            json.optDouble("t1"),
            json.optDouble("t2"),
            at
        )

        fun hearPlay(said: RoomPlay) {
            if (said.seq < play.seq) return
            heardAt = now()
            val isOther = said.song != play.song || said.next != play.next
            play = said
            if (isOther) find()
            wake.trySend(Unit)
        }

        private fun find() {
            val wanted = listOfNotNull(play.song, play.next).filter { it !in found }
            if (wanted.isEmpty()) return follow()
            finding?.cancel()
            finding = launch(jobs) {
                found += wanted.zip(own.find(wanted))
                follow()
                wake.trySend(Unit)
            }
        }

        private fun follow() {
            val current = found[play.song]?.id
            if (current != null && sound.place().id == current) sound.follow(next())
        }

        private fun next() = play.next?.let(found::get)

        fun should(): Double? {
            if (!play.playing) return play.positionMs.toDouble()
            return clock.ahead?.let { ahead -> now() + ahead - (play.zeroAt ?: return null) }
        }

        private fun step(): State {
            val song = play.song
            val track = found[song]
            return when {
                song == null || !play.playing || isLost -> State.PAUSED.also { pace.stop() }

                song !in found -> State.WAITING

                track == null -> State.NO_SONG.also { pace.stop() }

                sound.place().let {
                    it.failed && it.id == track.id
                } -> State.ERROR.also { pace.stop() }

                else -> move(track, song)
            }
        }

        private fun move(track: Track, song: HandoffSong): State {
            // Without the clock it goes on as it did.
            val should = should() ?: return if (pace.muted) State.WAITING else State.PLAYING
            val end = (song.durationSec ?: track.duration)?.let { it * SECOND_MS - END_MS }
            // The next song may start here a little before the PC says so.
            val isAhead = end != null && should > end && sound.place().id == next()?.id
            if (!isAhead) pace.step(track, next(), should, now())
            return if (pace.muted) State.WAITING else State.PLAYING
        }

        private fun report(state: State) {
            show(state)
            if (state == said && now() - saidAt < REPORT_MS) return
            said = state
            saidAt = now()
            val off = pace.off.takeIf { state == State.PLAYING }
            line.sendRoom(device, state(play, state.word, off))
        }

        private fun show(state: State) {
            mutableView.value = View(name, play, state, found[play.song], isConnected)
        }
    }

    private companion object {
        const val ASKS = 8
        const val ASK_MS = 50L
        const val ASK_AGAIN_MS = 5_000L
        const val LOOK_MS = 1_000L
        const val SOON_MS = 20L
        const val PAUSE_MS = 2_000L
        const val LOST_MS = 10_000L
        const val GIVE_UP_MS = 300_000L
        const val SILENT_MS = 15_000
        const val REPORT_MS = 5_000
        const val SECOND_MS = 1_000L
        const val END_MS = 3_000L
    }
}
