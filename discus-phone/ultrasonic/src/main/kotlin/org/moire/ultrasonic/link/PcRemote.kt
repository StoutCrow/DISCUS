/*
 * PcRemote.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import android.util.Base64
import java.util.UUID
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Job
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import org.json.JSONObject

/**
 * The player of one paired PC, seen and controlled from here by the rules of Disctop's
 * docs/remote.md. The PC decides: this only shows what the user set until the PC has answered.
 * For one thread.
 */
class PcRemote(private val link: DeviceLink, val device: String, private val now: () -> Long) {
    enum class Contact { LOOKING, TOO_OLD, NOT_ALLOWED, OPEN }

    data class View(
        val contact: Contact = Contact.LOOKING,
        val state: RemoteState? = null,
        /** When [state] was true, by the clock of the phone. */
        val saidAt: Long = 0,
        val songs: Map<Int, HandoffSong> = emptyMap(),
        /** By its name in the state. */
        val cover: Pair<String, ByteArray>? = null
    )

    enum class Refusal { QUEUE_CHANGED, NOTHING, OTHER }

    /** What the user set, until a state has it in it. */
    private class Wish(val key: String, val change: (RemoteState) -> RemoteState) {
        var done = false
    }

    private val mutableView = MutableStateFlow(View())
    val view: StateFlow<View> = mutableView
    var onRefused: (Refusal) -> Unit = {}

    private var said: RemoteState? = null
    private var open = ""
    private val wishes = LinkedHashMap<String, Wish>()
    private var listAsk: Pair<String, Int>? = null
    private var coverAsk: String? = null
    private var noCover: String? = null
    private var volume: Job? = null
    private var nextVolume: Int? = null

    /** For as long as the screen is there; it says goodbye when that ends. */
    suspend fun follow() = coroutineScope {
        // Listening before the first question goes out.
        launch(start = CoroutineStart.UNDISPATCHED) {
            link.remote.collect { (from, message) -> if (from == device) hear(message.json) }
        }
        link.linked.map { list -> list.find { it.id == device } }
            .distinctUntilChanged { a, b -> a?.session === b?.session }
            .collectLatest { pc ->
                forget()
                when {
                    pc == null -> mutableView.value = View()

                    !pc.remote -> mutableView.value = View(Contact.TOO_OLD)

                    else -> try {
                        ask()
                        awaitCancellation()
                    } finally {
                        link.sendRemote(device, message("remote-close", open))
                    }
                }
            }
    }

    private fun forget() {
        said = null
        wishes.clear()
        listAsk = null
        coverAsk = null
        nextVolume = null
    }

    /** Also to try again after the user allowed it on the PC. */
    fun ask() {
        forget()
        open = newId()
        link.sendRemote(device, message("remote-open", open))
    }

    private fun hear(json: JSONObject) {
        val id = json.optString("id")
        when (json.optString("type")) {
            "remote-off" -> {
                forget()
                mutableView.value = View(Contact.NOT_ALLOWED)
            }

            "remote-state" -> if (id == open) RemoteState.of(json)?.let(::hearState)

            "remote-done" -> hearDone(id, json)

            "remote-queue" -> if (id == listAsk?.first) hearSongs(json)

            "remote-picture" -> if (id == coverAsk) hearCover(json)
        }
    }

    private fun hearState(state: RemoteState) {
        val before = said
        if (before != null && state.seq < before.seq) return
        said = state
        wishes.values.removeAll { it.done }
        mutableView.update {
            it.copy(
                contact = Contact.OPEN,
                saidAt = now(),
                songs = if (before?.queue == state.queue) it.songs else emptyMap(),
                cover = it.cover?.takeIf { (name, _) -> name == state.cover }
            )
        }
        if (before?.queue != state.queue) listAsk = null
        show()
        askForCover(state)
    }

    private fun show() {
        val state = said ?: return
        mutableView.update {
            it.copy(state = wishes.values.fold(state) { all, wish -> wish.change(all) })
        }
    }

    private fun hearDone(id: String, json: JSONObject) {
        if (json.optBoolean("ok")) {
            wishes[id]?.done = true
            return
        }
        wishes.remove(id)
        show()
        onRefused(
            when (json.optString("reason")) {
                "queue-changed" -> Refusal.QUEUE_CHANGED
                "nothing" -> Refusal.NOTHING
                else -> Refusal.OTHER
            }
        )
    }

    fun play(on: Boolean) = act(if (on) "play" else "pause") { state ->
        // The place stays where it was seen when the button was pressed.
        val at = state.positionAfter(now() - view.value.saidAt)
        state.copy(playing = on, positionMs = at)
    }

    fun skip(forward: Boolean) = act(if (forward) "next" else "previous")

    fun seek(toMs: Long) = act("seek", { put("positionMs", toMs) }) { it.copy(positionMs = toMs) }

    fun shuffle(on: Boolean) = act("shuffle", { put("on", on) }) { it.copy(shuffle = on) }

    fun repeat(mode: LinkMessage.Repeat) =
        act("repeat", { put("mode", mode.name.lowercase()) }) { it.copy(repeat = mode) }

    fun jump(index: Int) = act("jump", { inQueue(index) })
    fun remove(index: Int) = act("remove", { inQueue(index) })

    fun move(index: Int, to: Int) = act("move", { inQueue(index).put("to", to) })

    private fun JSONObject.inQueue(index: Int) =
        put("queue", said?.queue.orEmpty()).put("index", index)

    /** At most ten a second while a slider is dragged, and always the last one. */
    suspend fun volume(level: Int) = coroutineScope {
        nextVolume = level
        if (volume?.isActive == true) return@coroutineScope
        volume = coroutineContext[Job]
        while (true) {
            val now = nextVolume ?: break
            nextVolume = null
            act("volume", { put("level", now) }) { it.copy(volume = now) }
            delay(VOLUME_MS)
        }
    }

    private fun act(
        action: String,
        with: JSONObject.() -> Unit = {},
        change: (RemoteState) -> RemoteState = { it }
    ) {
        val id = newId()
        val message = message("remote-do", id)
        message.json.put("action", action)
        message.json.with()
        if (!link.sendRemote(device, message)) return
        val key = if (action == "pause") "play" else action
        // Only the last word about each thing counts.
        wishes.values.removeAll { it.key == key }
        wishes[id] = Wish(key, change)
        show()
    }

    /** Asks for the songs of the queue around [index] unless they are there or on their way. */
    fun need(index: Int) {
        val state = said ?: return
        if (listAsk != null || index !in 0 until state.total) return
        val songs = view.value.songs
        if (index in songs) return
        val from = (index - index % PAGE..index).first { it !in songs }
        val id = newId()
        listAsk = id to index
        val ask = message("remote-list", id)
        ask.json.put("from", from).put("count", PAGE)
        if (!link.sendRemote(device, ask)) listAsk = null
    }

    private fun hearSongs(json: JSONObject) {
        val wanted = listAsk?.second ?: return
        listAsk = null
        // Of a queue that is gone; the newest state had them asked for again.
        if (json.optString("queue") != said?.queue) return
        val from = json.optInt("from")
        val list = json.optJSONArray("songs") ?: return
        val songs = (0 until list.length()).mapNotNull { i ->
            list.optJSONObject(i)?.let { from + i to HandoffSong.from(it) }
        }
        if (songs.isEmpty()) return
        mutableView.update { it.copy(songs = it.songs + songs) }
        // A page may have fewer songs than were asked for.
        need(wanted)
    }

    private fun askForCover(state: RemoteState) {
        val name = state.cover ?: return
        if (coverAsk != null || name == noCover || view.value.cover?.first == name) return
        val id = newId()
        coverAsk = id
        val ask = message("remote-cover", id)
        ask.json.put("cover", name)
        if (!link.sendRemote(device, ask)) coverAsk = null
    }

    private fun hearCover(json: JSONObject) {
        coverAsk = null
        val name = json.optString("cover")
        // Gone meanwhile, or too big: asking again gives the same.
        val data = json.optString("data").ifEmpty { null } ?: return Unit.also { noCover = name }
        val picture = try {
            Base64.decode(data, Base64.DEFAULT)
        } catch (@Suppress("SwallowedException") e: IllegalArgumentException) {
            return
        }
        if (name == said?.cover) mutableView.update { it.copy(cover = name to picture) }
        said?.let(::askForCover)
    }

    private fun message(type: String, id: String) =
        LinkMessage.Remote(JSONObject().put("type", type).put("id", id))

    private fun newId() = UUID.randomUUID().toString()

    private companion object {
        const val PAGE = 50
        const val VOLUME_MS = 100L
    }
}
