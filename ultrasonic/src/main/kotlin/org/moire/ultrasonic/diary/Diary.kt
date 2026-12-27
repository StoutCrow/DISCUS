/*
 * Diary.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.diary

import java.io.File
import java.io.IOException
import java.util.UUID
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.discs.SharedLines
import org.moire.ultrasonic.discs.orWithout
import org.moire.ultrasonic.discs.words
import org.moire.ultrasonic.service.HistoryFolder
import timber.log.Timber

/** The pictures that every device has. */
interface PictureFolder {
    /** Where each of them is, by name. */
    @Throws(IOException::class)
    fun all(): Map<String, Any>

    @Throws(IOException::class)
    fun put(name: String, bytes: ByteArray)

    @Throws(IOException::class)
    fun delete(name: String)
}

/** The concerts and events of every device, with their songs, tickets and photos. */
class Diary(
    private val folder: File,
    private val device: DiscDevice,
    private val shared: () -> HistoryFolder?,
    private val sharedPictures: () -> PictureFolder?,
    private val now: () -> Long = System::currentTimeMillis
) {
    data class Entry(
        val event: DiaryEvent,
        val songs: List<DiarySong>,
        val pictures: List<DiaryPicture>
    )

    /** Newest first; [lines] are what a backup holds. */
    data class State(
        val entries: List<Entry> = emptyList(),
        val lines: List<DiaryLine> = emptyList()
    )

    private val lines = SharedLines(DiaryLine.FILE, File(folder, "diary.jsonl"), device)
    private val pictures = File(folder, "pictures")
    private var synced: Map<String, Any> = emptyMap()
    private val mutableState = MutableStateFlow(State())
    val state: StateFlow<State> = mutableState

    @Synchronized
    fun refresh() {
        try {
            val folder = shared()
            if (folder == null) {
                lines.forgetOthers()
                synced = emptyMap()
            } else {
                lines.exchange(folder, folder.files())
            }
            show()
            sharedPictures()?.let(::exchange)
        } catch (e: IOException) {
            Timber.i(e, "The shared diary could not be used")
        } catch (e: SecurityException) {
            Timber.w(e, "The shared folder may not be used any more")
        }
        show()
    }

    /** Puts the pictures made here in the folder, and takes away those of what is gone. */
    private fun exchange(there: PictureFolder) {
        val winners = lines.winners()
        val mine = winners.values.filter {
            it.what == DiaryLine.What.PICTURE && it.json.words("from") == device.id()
        }
        val (gone, kept) = mine.partition {
            it.removed || winners["${DiaryLine.What.EVENT.word}|${it.event}"]?.removed == true
        }
        val names = there.all()
        gone.mapNotNull { it.picture }.forEach { name ->
            File(pictures, name).delete()
            if (name in names) there.delete(name)
        }
        kept.mapNotNull { it.picture }.filter { it !in names }.forEach { name ->
            val file = File(pictures, name)
            if (file.isFile) there.put(name, file.readBytes())
        }
        synced = names
    }

    private fun show() {
        val there = lines.winners().values.filter { !it.removed }
        val byEvent = there.groupBy { it.event }
        val entries = there.filter { it.what == DiaryLine.What.EVENT }.mapNotNull { line ->
            val event = DiaryEvent.of(line.event, line.json) ?: return@mapNotNull null
            val parts = byEvent.getValue(line.event)
            Entry(
                event,
                parts.find { it.what == DiaryLine.What.SONGS }?.let { DiarySong.all(it.json) }
                    .orEmpty(),
                parts.filter { it.what == DiaryLine.What.PICTURE }
                    .sortedBy { it.json.optLong("addedAt") }.map(::pictureOf)
            )
        }.sortedWith { one, other -> DiaryEvent.ORDER.compare(one.event, other.event) }
        mutableState.value = State(entries, there)
    }

    private fun pictureOf(line: DiaryLine): DiaryPicture {
        val name = line.picture.orEmpty()
        return DiaryPicture(
            line.event,
            name,
            line.json.words("role") == TICKET,
            line.json.words("caption"),
            File(pictures, name).takeIf { it.isFile } ?: synced[name]
        )
    }

    /** One without an id, or a date it was added, is new. */
    @Throws(IOException::class)
    fun save(event: DiaryEvent): DiaryEvent {
        val whole = event.copy(
            id = event.id.ifEmpty { UUID.randomUUID().toString() },
            addedAt = event.addedAt.takeIf { it > 0 } ?: now()
        )
        change(DiaryLine.blank(DiaryLine.What.EVENT, whole.id)) { whole.into(this) }
        return whole
    }

    @Throws(IOException::class)
    fun save(event: String, songs: List<DiarySong>) =
        change(DiaryLine.blank(DiaryLine.What.SONGS, event)) {
            put("songs", DiarySong.written(songs))
        }

    /** [jpeg] is a small copy without anything of where it was made. */
    @Synchronized
    @Throws(IOException::class)
    fun add(event: String, jpeg: ByteArray, isTicket: Boolean) {
        val name = "${UUID.randomUUID()}.jpg"
        pictures.mkdirs()
        File(pictures, name).writeBytes(jpeg)
        change(DiaryLine.blank(DiaryLine.What.PICTURE, event, name)) {
            put("role", if (isTicket) TICKET else "photo").put("from", device.id())
                .put("addedAt", now())
        }
    }

    @Throws(IOException::class)
    fun caption(picture: DiaryPicture, text: String?) =
        change(DiaryLine.blank(DiaryLine.What.PICTURE, picture.event, picture.name)) {
            orWithout("caption", text)
        }

    @Throws(IOException::class)
    fun remove(picture: DiaryPicture) =
        change(DiaryLine.blank(DiaryLine.What.PICTURE, picture.event, picture.name)) {
            put("removed", true)
        }

    /** Its songs stay, for when it comes back. */
    @Synchronized
    @Throws(IOException::class)
    fun remove(event: String) = put(
        lines.winners().values
            .filter { it.event == event && it.what != DiaryLine.What.SONGS && !it.removed }
            .map { changed(it) { put("removed", true) } }
    )

    /** Adds what a backup held; what is here stays. */
    @Synchronized
    @Throws(IOException::class)
    fun bring(added: List<DiaryLine>) {
        val here = lines.winners()
        put(
            added.filter { here[it.key]?.removed != false }.map { line ->
                val after = (here[line.key]?.changedAt ?: 0) + 1
                line.with { put("changedAt", maxOf(now(), after)) }
            }
        )
    }

    @Synchronized
    @Throws(IOException::class)
    fun takeAway(line: DiaryLine) = change(line) { put("removed", true) }

    @Synchronized
    private fun change(blank: DiaryLine, change: org.json.JSONObject.() -> Unit) =
        put(listOf(changed(lines.winners()[blank.key] ?: blank, change)))

    private fun changed(line: DiaryLine, change: org.json.JSONObject.() -> Unit) = line.with {
        remove("removed")
        change()
        put("changedAt", maxOf(now(), line.changedAt + 1))
    }

    private fun put(changed: List<DiaryLine>) {
        lines.save(changed) { line, _ -> line }
        show()
        refresh()
    }

    private companion object {
        const val TICKET = "ticket"
    }
}
