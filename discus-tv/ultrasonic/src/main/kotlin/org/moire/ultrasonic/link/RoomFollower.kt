/*
 * RoomFollower.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

/** The player, as far as playing along needs it. */
interface RoomDeck {
    /** Takes the place of the queue with these two, paused. False when the first isn't here. */
    suspend fun load(song: HandoffSong, next: HandoffSong?): Boolean

    /** Keeps the song that now plays and puts [next] after it. */
    suspend fun follow(next: HandoffSong?)

    suspend fun positionMs(): Long
    val playing: Boolean

    /** The second of the two is playing. */
    val onNext: Boolean

    /** False once someone here has put something else on. */
    val ours: Boolean

    suspend fun seek(positionMs: Long)
    suspend fun play()
    suspend fun pause()
    suspend fun speed(speed: Float)

    /** The queue from before comes back, paused. */
    suspend fun restore()
}

/**
 * Plays along with a PC (rooms.md): the PC leads, this side works out where the song should be
 * and gets itself there. Everything runs on [scope]'s one thread.
 */
class RoomFollower(
    private val scope: CoroutineScope,
    private val deck: RoomDeck,
    private val now: () -> Double
) : RoomGuest {
    private class Room(val id: String, val pc: String, var play: LinkMessage.RoomPlay) {
        var heardAt = 0.0
        var loaded: HandoffSong? = null
        var after: HandoffSong? = null
        var missing = false
        var state = WAITING
        var offMs = 0L
        var saidAt = 0.0
        var checkedAt = 0.0
        var soughtAt = 0.0

        /** The next check is the first since a start: it shows how late this device begins. */
        var fresh = false

        /** Where a paused start will begin, on the song's own time. */
        var startAt: Long? = null
    }

    private val clock = RoomClock()
    private var room: Room? = null
    private var send: ((LinkMessage) -> Boolean)? = null
    private var sender: String? = null
    private var asking: Job? = null
    private var following: Job? = null
    private val dropped = HashSet<String>()

    /** How long after play() the sound really moves here; learned, and started that early. */
    private var lateMs = 0L

    private val mutableWith = MutableStateFlow<String?>(null)

    /** The PC this device plays along with, or null. */
    val with: StateFlow<String?> = mutableWith

    override fun joined(pc: String, send: (LinkMessage) -> Boolean) {
        scope.launch {
            if (room != null && room?.pc != pc) return@launch
            sender = pc
            this@RoomFollower.send = send
            clock.clear()
            asking?.cancel()
            asking = launch {
                repeat(FIRST_ASKS) {
                    ask()
                    delay(ASK_GAP_MS)
                }
                while (isActive) {
                    delay(SAY_MS)
                    ask()
                }
            }
            // It must hear that this device left, should the connection have dropped first.
            dropped.forEach { send(LinkMessage.RoomState(it, 0, LEFT, 0)) }
        }
    }

    override fun left(pc: String) {
        scope.launch {
            if (sender != pc) return@launch
            send = null
            asking?.cancel()
        }
    }

    override fun hear(pc: String, message: LinkMessage) {
        val arrived = now()
        scope.launch {
            when (message) {
                is LinkMessage.Clock -> if (pc == sender) {
                    clock.add(message.t0, message.t1, message.t2, arrived)
                }

                is LinkMessage.RoomPlay -> play(pc, message, arrived)

                is LinkMessage.RoomEnd -> {
                    dropped -= message.id
                    if (room?.id == message.id) end()
                }

                else -> Unit
            }
        }
    }

    /** Someone here pressed a button: the PC does it, and tells what came of it. */
    fun press(action: String, positionMs: Long? = null) {
        val id = room?.id ?: return
        send?.invoke(LinkMessage.RoomDo(id, action, positionMs))
    }

    /** Someone here takes this device out of the room. */
    fun leave() {
        scope.launch {
            val id = room?.id ?: return@launch
            dropped += id
            send?.invoke(LinkMessage.RoomState(id, room?.play?.seq ?: 0, LEFT, 0))
            end()
        }
    }

    private fun play(pc: String, message: LinkMessage.RoomPlay, arrived: Double) {
        if (message.id in dropped) return
        val known = room?.takeIf { it.id == message.id }
        if (known != null) {
            if (message.seq < known.play.seq) return
            known.play = message
            known.heardAt = arrived
            return
        }
        // An invitation.
        val entered = Room(message.id, pc, message).also { it.heardAt = arrived }
        room = entered
        RoomMode.on = true
        mutableWith.value = pc
        following?.cancel()
        following = scope.launch {
            deck.pause()
            while (isActive) {
                tick(entered)
                delay(TICK_MS)
            }
        }
    }

    private suspend fun tick(room: Room) {
        if (now() - room.heardAt > SILENT_MS) return end()
        if (room.loaded != null && !deck.ours) return leave()
        val play = room.play
        val song = play.song
        when {
            song == null -> quiet(room, NO_SONG)
            !open(room, song) -> quiet(room, NO_SONG)
            !play.playing -> paused(room)
            else -> inStep(room, song)
        }
        if (now() - room.saidAt > SAY_MS) say(room, room.state)
    }

    /** False when the song can't be found here. */
    private suspend fun open(room: Room, song: HandoffSong): Boolean {
        val next = room.play.next
        if (song == room.loaded) {
            if (next != room.after && !deck.onNext) {
                room.after = next
                deck.follow(next)
            }
            return !room.missing
        }
        val went = song == room.after && deck.onNext
        room.loaded = song
        room.after = next
        room.startAt = null
        if (went) {
            room.missing = false
            deck.follow(next)
        } else {
            say(room, WAITING)
            room.missing = !deck.load(song, next)
        }
        return !room.missing
    }

    private suspend fun quiet(room: Room, state: String) {
        deck.pause()
        room.startAt = null
        say(room, state)
    }

    private suspend fun paused(room: Room) {
        val at = room.play.positionMs
        if (deck.playing) deck.pause()
        if (room.state != PAUSED || kotlin.math.abs(deck.positionMs() - at) > RoomRules.FAR_MS) {
            deck.seek(at)
        }
        room.startAt = null
        say(room, PAUSED)
    }

    private suspend fun inStep(room: Room, song: HandoffSong) {
        val ahead = clock.ahead ?: return
        // Once this device has gone on by itself, the next song's time counts.
        val onNext = deck.onNext && song == room.loaded
        val zero = (if (onNext) room.play.nextZeroAtMs else room.play.zeroAtMs) ?: return
        val expected = (now() + ahead - zero).toLong()
        val start = room.startAt
        when {
            start != null -> if (expected >= start - lateMs) {
                room.startAt = null
                room.fresh = true
                room.checkedAt = now()
                deck.play()
                say(room, PLAYING)
            }

            !deck.playing -> if (now() - room.soughtAt > SEEK_GAP_MS || room.state != PLAYING) {
                // Silent at a place a little ahead, to start there on time.
                val at = (expected + LEAD_MS).coerceAtLeast(0)
                deck.speed(1f)
                deck.seek(at)
                room.startAt = at
                room.soughtAt = now()
                say(room, WAITING)
            }

            now() - room.checkedAt >= CHECK_MS -> {
                room.checkedAt = now()
                room.offMs = deck.positionMs() - expected
                learn(room)
                when (val step = RoomRules.step(room.offMs)) {
                    is RoomRules.Step.Speed -> deck.speed(step.speed)
                    RoomRules.Step.Seek -> if (now() - room.soughtAt > SEEK_GAP_MS) deck.pause()
                }
            }
        }
    }

    private fun learn(room: Room) {
        if (!room.fresh) return
        room.fresh = false
        // Further out than a start can be: something stalled, so there is nothing to learn.
        if (kotlin.math.abs(room.offMs) > MOST_LATE_MS) return
        // All of it the first time, then half, so one odd start doesn't undo the rest.
        val part = if (lateMs == 0L) room.offMs else room.offMs / 2
        lateMs = (lateMs - part).coerceIn(0L, MOST_LATE_MS)
    }

    private fun say(room: Room, state: String) {
        val changed = room.state != state
        room.state = state
        if (changed || now() - room.saidAt > SAY_MS) {
            room.saidAt = now()
            send?.invoke(LinkMessage.RoomState(room.id, room.play.seq, state, room.offMs))
        }
    }

    private suspend fun end() {
        if (room == null) return
        room = null
        following?.cancel()
        mutableWith.value = null
        // Not cancelled with the loop that may have called this.
        scope.launch {
            deck.speed(1f)
            deck.pause()
            deck.restore()
            RoomMode.on = false
        }
    }

    private fun ask() {
        send?.invoke(LinkMessage.Clock(now()))
    }

    private companion object {
        const val WAITING = "waiting"
        const val PLAYING = "playing"
        const val PAUSED = "paused"
        const val NO_SONG = "no-song"
        const val LEFT = "left"
        const val FIRST_ASKS = 8
        const val ASK_GAP_MS = 50L
        const val SAY_MS = 5_000L
        const val TICK_MS = 20L
        const val CHECK_MS = 1_000.0
        const val LEAD_MS = 700L

        /** Less than the lead, or the start would be in the past. */
        const val MOST_LATE_MS = 600L
        const val SEEK_GAP_MS = 2_000.0
        const val SILENT_MS = 15_000.0
    }
}
