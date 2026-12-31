/*
 * DeviceLink.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import java.util.concurrent.ConcurrentHashMap
import javax.net.SocketFactory
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import org.moire.ultrasonic.util.CoroutinePatterns

/** Takes the queues that a PC sends here. */
interface HandoffTaker {
    /** Null when there is nothing to answer. */
    suspend fun take(handoff: LinkMessage.Handoff, from: String): LinkMessage.Result?
    fun cancel(id: String)
}

/** A device that can play along with the PC (see rooms.md). */
interface RoomGuest {
    /** A connection to a PC is there, or gone. */
    fun joined(pc: String, send: (LinkMessage) -> Boolean)
    fun left(pc: String)
    fun hear(pc: String, message: LinkMessage)
}

/** A device that can be controlled as a speaker by a PC or phone (see remote.md). */
interface RemoteGuest {
    fun joined(pc: String, send: (LinkMessage) -> Boolean)
    fun left(pc: String)
    fun hear(pc: String, message: LinkMessage)
}

/**
 * Stays connected with the paired PCs while the app is open. This side always calls: the phone
 * opens no port. Songs go both ways over that one connection.
 */
class DeviceLink(
    private val devices: PairedDevices,
    private val me: Me,
    private val home: Home,
    private val taker: HandoffTaker,
    dispatcher: CoroutineDispatcher = Dispatchers.IO
) : CoroutineScope by CoroutinePatterns.loggingScope(dispatcher) {
    class Me(val id: () -> String, val name: () -> String)

    /** Set before [start] where this device plays along. */
    @Volatile
    var room: RoomGuest? = null

    /** Set before [start] where this device can be controlled as a speaker. */
    @Volatile
    var remote: RemoteGuest? = null

    /** [sockets] gives null when that address is not on the network the phone is in. */
    class Home(val sockets: (host: String) -> SocketFactory?, val find: () -> Flow<FoundDevice>)

    class Linked(val id: String, val name: String, internal val session: LinkSession)

    enum class PairResult { PAIRED, DECLINED, EXPIRED, UNREACHABLE, NOT_KEPT }

    private val mutableLinked = MutableStateFlow<List<Linked>>(emptyList())

    /** The PCs a song can go to right now. */
    val linked: StateFlow<List<Linked>> = mutableLinked

    private val answers = ConcurrentHashMap<String, CompletableDeferred<LinkMessage.Result>>()
    private val seen = MutableSharedFlow<String>(extraBufferCapacity = SEEN_KEPT)
    private var running: Job? = null
    private var stopping: Job? = null

    @Synchronized
    fun start() {
        stopping?.cancel()
        if (running?.isActive == true) return
        running = launch {
            devices.all.map { list -> list.map { it.id to it.token } }.distinctUntilChanged()
                .collectLatest { list ->
                    coroutineScope {
                        if (list.isNotEmpty()) launch { follow() }
                        list.forEach { (id, _) -> launch { keep(id) } }
                    }
                }
        }
    }

    /** Not at once: the screen may only turn, and an answer may still be on its way. */
    @Synchronized
    fun stop() {
        stopping?.cancel()
        stopping = launch {
            delay(STOP_MS)
            running?.cancel()
        }
    }

    /** The PC asks its user first, so this can take a while. */
    suspend fun pair(link: PairLink): PairResult {
        val sockets = home.sockets(link.host) ?: return PairResult.UNREACHABLE
        val session = LinkSession.open(link.host, link.port, link.fingerprint, sockets)
        try {
            session.send(LinkMessage.Pair(me.id(), me.name(), link.secret))
            return when (val answer = session.next(PAIR_MS)) {
                is LinkMessage.Paired -> keepDevice(link, answer.token)

                is LinkMessage.PairRefused ->
                    if (answer.reason == DECLINED) PairResult.DECLINED else PairResult.EXPIRED

                else -> PairResult.UNREACHABLE
            }
        } finally {
            session.close()
        }
    }

    private fun keepDevice(link: PairLink, token: String): PairResult {
        val device =
            PairedDevice(link.id, link.name, link.fingerprint, token, link.host, link.port)
        return keep(device)
    }

    /**
     * Pairing without a code to scan: both screens show a number. [show] gets it, [agreed]
     * returns once the person here says the PC shows the same one.
     */
    suspend fun pairByNumber(
        pc: FoundDevice,
        show: (String) -> Unit,
        agreed: suspend () -> Boolean
    ): PairResult {
        val sockets = home.sockets(pc.host) ?: return PairResult.UNREACHABLE
        val trust = FirstTrust()
        val session = LinkSession.open(pc.host, pc.port, trust, sockets)
        try {
            val nonce = TvPairing.nonce()
            session.send(LinkMessage.PairAsk(me.id(), me.name(), TvPairing.commit(nonce)))
            val answer = session.next(WELCOME_MS)
            val certificate = trust.seen?.encoded
            val theirs = (answer as? LinkMessage.PairNonce)?.let { TvPairing.bytes(it.nonce) }
            if (theirs == null || certificate == null) return refused(answer)
            session.send(LinkMessage.PairReveal(TvPairing.text(nonce)))
            show(TvPairing.number(certificate, theirs, nonce, me.id(), me.name()))
            return coroutineScope {
                val mine = async { agreed() }
                when (val paired = session.next(PAIR_MS)) {
                    is LinkMessage.Paired ->
                        if (mine.await()) {
                            val fingerprint = Fingerprint.of(trust.seen!!)
                            keep(
                                PairedDevice(
                                    pc.id,
                                    pc.name,
                                    fingerprint,
                                    paired.token,
                                    pc.host,
                                    pc.port
                                )
                            )
                        } else {
                            PairResult.DECLINED
                        }

                    else -> refused(paired).also { mine.cancel() }
                }
            }
        } finally {
            session.close()
        }
    }

    private fun refused(answer: LinkMessage?) = when {
        answer !is LinkMessage.PairRefused -> PairResult.UNREACHABLE
        answer.reason == DECLINED -> PairResult.DECLINED
        else -> PairResult.EXPIRED
    }

    private fun keep(device: PairedDevice) =
        if (devices.add(device)) PairResult.PAIRED else PairResult.NOT_KEPT

    /** The PCs on the network now, for pairing. */
    fun nearby(): Flow<FoundDevice> = home.find()

    /** What the PC answers, whenever it does; null when it is not connected. */
    fun send(deviceId: String, handoff: LinkMessage.Handoff): Deferred<LinkMessage.Result>? {
        val answer = CompletableDeferred<LinkMessage.Result>()
        answers[handoff.id] = answer
        answer.invokeOnCompletion { answers.remove(handoff.id) }
        val sent = sessionOf(deviceId)?.send(handoff) == true
        if (!sent) answer.cancel()
        return answer.takeIf { sent }
    }

    fun cancel(deviceId: String, handoffId: String) {
        sessionOf(deviceId)?.send(LinkMessage.Cancel(handoffId))
    }

    private fun sessionOf(id: String) = linked.value.find { it.id == id }?.session

    private suspend fun follow() = home.find().collect { found ->
        devices.moved(found.id, found.host, found.port)
        seen.emit(found.id)
    }

    private suspend fun keep(id: String) {
        var failures = 0
        while (true) {
            val device = devices.all.value.find { it.id == id } ?: return
            val sockets = home.sockets(device.host)
            val worked = sockets != null && talk(device, sockets)
            failures = if (worked) 0 else (failures + 1).coerceAtMost(WAITS_MS.lastIndex)
            // Or until it shows up: Discus Desktop may just have been opened.
            withTimeoutOrNull(WAITS_MS[failures]) { seen.first { it == id } }
        }
    }

    /** Until the connection ends. False when there was none. */
    private suspend fun talk(device: PairedDevice, sockets: SocketFactory): Boolean {
        val session = LinkSession.open(device.host, device.port, device.fingerprint, sockets)
        try {
            val guest = room
            val remoteGuest = remote
            session.send(
                LinkMessage.Hello(
                    me.id(),
                    device.token,
                    rooms = guest != null,
                    remote = remoteGuest != null
                )
            )
            if (session.next(WELCOME_MS) !is LinkMessage.Welcome) {
                if (session.unpaired) devices.remove(device.id)
                return false
            }
            mutableLinked.update { it + Linked(device.id, device.name, session) }
            guest?.joined(device.name) { session.send(it) }
            remoteGuest?.joined(device.name) { session.send(it) }
            try {
                coroutineScope {
                    for (message in session.incoming) hear(message, session, device)
                }
            } finally {
                guest?.left(device.name)
                remoteGuest?.left(device.name)
            }
            return true
        } finally {
            mutableLinked.update { list -> list.filter { it.session !== session } }
            session.close()
        }
    }

    private fun CoroutineScope.hear(
        message: LinkMessage,
        session: LinkSession,
        device: PairedDevice
    ) {
        when (message) {
            is LinkMessage.Handoff -> launch {
                taker.take(message, device.name)?.let(session::send)
            }

            is LinkMessage.Cancel -> taker.cancel(message.id)

            is LinkMessage.Result -> answers[message.id]?.complete(message)

            is LinkMessage.Clock, is LinkMessage.RoomPlay, is LinkMessage.RoomEnd ->
                room?.hear(device.name, message)

            is LinkMessage.RemoteOpen,
            is LinkMessage.RemoteClose,
            is LinkMessage.RemoteList,
            is LinkMessage.RemoteCover,
            is LinkMessage.RemoteDo -> remote?.hear(device.name, message)

            else -> Unit
        }
    }

    private suspend fun LinkSession.next(waitMs: Long): LinkMessage? =
        withTimeoutOrNull(waitMs) { incoming.receiveCatching().getOrNull() }

    private companion object {
        const val DECLINED = "declined"
        const val SEEN_KEPT = 8
        const val STOP_MS = 20_000L
        const val WELCOME_MS = 10_000L

        /** The PC gives its user two minutes. */
        const val PAIR_MS = 130_000L

        /** After a connection that worked, and after each one that did not. */
        val WAITS_MS = longArrayOf(1_000, 2_000, 5_000, 15_000, 30_000, 60_000)
    }
}
