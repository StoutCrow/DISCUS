/*
 * DiscShelf.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.moire.ultrasonic.service.HistoryFolder
import timber.log.Timber

/**
 * The lines of one kind of [DiscFile]: this phone's own, kept in [own] and published to the shared
 * folder, and those of the other devices, which are only read. Blocks.
 */
internal class DiscLines(
    private val file: DiscFile,
    private val own: File,
    private val device: DiscDevice
) {
    private class Read(val entry: HistoryFolder.Entry, val discs: List<Disc>)

    private val mine = LinkedHashMap<Pair<DiscFormat, String>, Disc>()
    private val others = HashMap<String, Read>()

    /** Own lines that can't be read are never written over. */
    private var unreadable = false

    init {
        try {
            if (own.exists()) keep(own.readText())
        } catch (e: IOException) {
            Timber.w(e, "The saved discs could not be read")
            unreadable = true
        }
    }

    private fun keep(text: String) {
        val discs = file.discs(text)
        // The next save drops what makes no sense, so that is put aside first.
        if (discs == null || discs.size < text.trim().lines().size - 1) {
            own.copyTo(File(own.path + ".bad"), overwrite = true)
        }
        discs.orEmpty().forEach { mine[it.key] = it }
    }

    /** What counts for each disc: its last change; at the same moment, the one that keeps it. */
    fun winners(): Map<Pair<DiscFormat, String>, Disc> {
        val all = mine.values.map { it to file.nameOf(device.id()) } +
            others.flatMap { (name, read) -> read.discs.map { it to name } }
        val order = compareBy<Pair<Disc, String>>(
            { it.first.changedAt },
            { !it.first.removed },
            { it.second }
        )
        return all.groupBy { it.first.key }.mapValues { (_, lines) -> lines.maxWith(order).first }
    }

    @Throws(IOException::class)
    fun save(changed: List<Disc>) {
        if (unreadable) throw IOException("The saved discs could not be read")
        val all = LinkedHashMap(mine)
        changed.forEach { all[it.key] = it }
        val next = File(own.path + ".tmp")
        own.parentFile?.mkdirs()
        next.writeText(file.text(device.id(), device.name, all.values))
        Files.move(next.toPath(), own.toPath(), StandardCopyOption.REPLACE_EXISTING)
        mine.putAll(all)
    }

    @Throws(IOException::class)
    fun exchange(shared: HistoryFolder) {
        val there = shared.files()
        val theirs = there.filter { file.isOne(it.name) && it.name != file.nameOf(device.id()) }
        others.keys.retainAll(theirs.mapTo(HashSet()) { it.name })
        theirs.forEach { entry ->
            val last = others[entry.name]?.entry
            if (last?.size == entry.size && last.changedAt == entry.changedAt) return@forEach
            file.discs(shared.read(entry.name))?.let { others[entry.name] = Read(entry, it) }
        }
        publish(shared, there)
    }

    private fun publish(shared: HistoryFolder, there: List<HistoryFolder.Entry>) {
        if (unreadable || mine.isEmpty()) return
        val name = file.nameOf(device.id())
        val text = file.text(device.id(), device.name, mine.values)
        if (there.none { it.name == name } || shared.read(name) != text) shared.replace(name, text)
    }
}

/** By what the other devices know this one. */
class DiscDevice(val id: () -> String, val name: String)

/**
 * The records, CDs and tapes the user owns and wants, the same on all their devices through a
 * folder they share. Nothing of it goes to a server. Everything here blocks but [state].
 */
class DiscShelf(
    folder: File,
    device: DiscDevice,
    private val shared: (DiscFile) -> HistoryFolder?,
    private val now: () -> Long = System::currentTimeMillis
) {
    data class State(val owned: List<Disc> = emptyList(), val wanted: List<Disc> = emptyList())

    /** What a barcode is: the album, in the [disc]'s format if that is known, and what is had. */
    data class Found(
        val disc: Disc,
        val sureOfFormat: Boolean,
        val owned: List<DiscFormat>,
        val wanted: List<DiscFormat>
    )

    private val discs = DiscLines(DiscFile.OWNED, File(folder, "owned.jsonl"), device)
    private val wishes = DiscLines(DiscFile.WISHES, File(folder, "wishes.jsonl"), device)
    private var codes: List<AlbumCodes> = emptyList()

    private val mutableState = MutableStateFlow(State())
    val state: StateFlow<State> = mutableState

    /** Brings this phone and the shared folder up to date with each other. */
    @Synchronized
    fun refresh() {
        attempt(DiscFile.OWNED, discs::exchange)
        attempt(DiscFile.WISHES, wishes::exchange)
        attempt(DiscFile.CODES) { there ->
            codes = there.files().filter { DiscFile.CODES.isOne(it.name) }
                .mapNotNull { DiscFile.CODES.codes(there.read(it.name)) }.flatten()
        }
        show()
    }

    private fun attempt(file: DiscFile, block: (HistoryFolder) -> Unit) {
        try {
            shared(file)?.let(block)
        } catch (e: IOException) {
            // Not there yet, or away: what is known stays, and is written next time.
            Timber.i(e, "The shared %s could not be used", file)
        } catch (e: SecurityException) {
            Timber.w(e, "The shared folder may not be used any more")
        }
    }

    private fun show() {
        val owned = discs.winners()
        mutableState.value = State(
            sorted(owned.values.filter { !it.removed }),
            sorted(wishes.winners().values.filter { isWanted(it, owned[it.key]) })
        )
    }

    private fun sorted(discs: List<Disc>) = discs.sortedWith(
        compareBy({ it.artist.lowercase() }, { it.album.lowercase() }, { it.format })
    )

    /** Getting a disc ends its wish, on whichever device; selling it doesn't bring that back. */
    private fun isWanted(wish: Disc, owned: Disc?) = !wish.removed &&
        (owned == null || (owned.removed && owned.changedAt < wish.changedAt))

    @Synchronized
    @Throws(IOException::class)
    fun own(disc: Disc) = put(discs, listOf(changed(discs, disc)))

    @Synchronized
    @Throws(IOException::class)
    fun disown(disc: Disc) = put(discs, listOf(changed(discs, disc.copy(removed = true))))

    @Synchronized
    @Throws(IOException::class)
    fun wish(disc: Disc, wanted: Boolean = true) = put(
        wishes,
        listOf(
            changed(
                wishes,
                disc.copy(removed = !wanted),
                discs.winners()[disc.key]?.changedAt ?: 0
            )
        )
    )

    /** Adds what a backup held, from when it was added then. */
    @Synchronized
    @Throws(IOException::class)
    fun bring(added: List<Disc>, wish: Boolean) {
        val lines = if (wish) wishes else discs
        val owned = if (wish) discs.winners() else emptyMap()
        val changed = added.map { disc ->
            val line = changed(lines, disc.copy(removed = false), owned[disc.key]?.changedAt ?: 0)
            line.copy(addedAt = disc.addedAt.takeIf { it > 0 } ?: line.addedAt)
        }
        put(lines, changed)
    }

    /** Puts [new] in the place of [old]: with other names or another format it is another disc. */
    @Synchronized
    @Throws(IOException::class)
    fun correct(old: Disc, new: Disc, wish: Boolean) {
        val lines = if (wish) wishes else discs
        val at = maxOf(now(), (lines.winners()[new.key]?.changedAt ?: 0) + 1)
        val release = old.releaseId.takeIf { new.barcode == old.barcode }
        val line = new.copy(
            addedAt = old.addedAt,
            changedAt = at,
            releaseId = release,
            removed = false,
            line = lines.winners()[old.key]?.line ?: old.line
        )
        val gone = changed(lines, old.copy(removed = true)).takeIf { old.key != new.key }
        put(lines, listOfNotNull(gone, line))
    }

    private fun changed(lines: DiscLines, disc: Disc, after: Long = 0): Disc {
        val before = lines.winners()[disc.key]
        val time = now()
        return disc.copy(
            year = disc.year ?: before?.year,
            barcode = disc.barcode ?: before?.barcode,
            releaseId = disc.releaseId ?: before?.releaseId,
            addedAt = before?.takeIf { !it.removed }?.addedAt ?: time,
            changedAt = maxOf(time, maxOf(before?.changedAt ?: 0, after) + 1),
            line = before?.line ?: disc.line
        )
    }

    private fun put(lines: DiscLines, changed: List<Disc>) {
        lines.save(changed)
        refresh()
    }

    /** What is had of an album, for one that was looked up by name. */
    fun about(disc: Disc, sureOfFormat: Boolean = true): Found {
        val (owned, wanted) = state.value
        fun formats(discs: List<Disc>) =
            discs.filter { it.albumKey == disc.albumKey }.map { it.format }.sorted()
        return Found(disc, sureOfFormat, formats(owned), formats(wanted))
    }

    /** Each album that has this barcode. None means that it can't be told without a lookup. */
    @Synchronized
    fun find(barcode: String): List<Found> {
        val code = Disc.sameCode(barcode) ?: return emptyList()
        // A wish that ended still knows its number, which the disc bought since may not.
        val numbered = (discs.winners().values.filter { !it.removed } + wishes.winners().values)
            .filter { Disc.sameCode(it.barcode) == code }
            .map { it.copy(barcode = barcode) to true }
        val listed = codes.flatMap { album ->
            album.codes.filter { Disc.sameCode(it.first) == code }.map { (_, format) ->
                Disc(
                    format ?: DiscFormat.CD,
                    album.artist,
                    album.album,
                    barcode = barcode
                ) to (format != null)
            }
        }.sortedBy { !it.second }
        return (numbered + listed).distinctBy { it.first.albumKey }
            .map { (disc, sure) -> about(disc.copy(removed = false), sure) }
    }
}
