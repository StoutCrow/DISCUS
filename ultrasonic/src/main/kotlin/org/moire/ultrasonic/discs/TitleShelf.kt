/*
 * TitleShelf.kt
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

/** The files of one kind that other devices share; only those that changed are read again. */
private class Theirs<T : Any>(private val prefix: String, private val parse: (String) -> T?) {
    private val read = HashMap<String, Pair<HistoryFolder.Entry, T?>>()

    val all: Map<String, T>
        get() = read.mapNotNull { (name, file) -> file.second?.let { name to it } }.toMap()

    @Throws(IOException::class)
    fun read(shared: HistoryFolder, there: List<HistoryFolder.Entry>, mine: String? = null) {
        val files = there.filter { it.name != mine && isOne(it.name) }
        read.keys.retainAll(files.mapTo(HashSet()) { it.name })
        files.filter { read[it.name]?.first != it }
            .forEach { read[it.name] = it to parse(shared.read(it.name)) }
    }

    private fun isOne(file: String) =
        file.startsWith("$prefix-") && file.endsWith(".jsonl") && "sync-conflict" !in file

    fun forget() = read.clear()
}

/**
 * The movies and games the user owns on a disc, the same on all their devices through a folder
 * they share, and the Steam games that a PC lists there. Everything here blocks but [state].
 */
class TitleShelf(
    folder: File,
    private val device: DiscDevice,
    private val shared: () -> HistoryFolder?,
    private val now: () -> Long = System::currentTimeMillis
) {
    data class State(
        val titles: List<Title> = emptyList(),
        val steam: List<SteamGame> = emptyList()
    )

    private val own = File(folder, "titles.jsonl")
    private val mine = LinkedHashMap<String, Title>()
    private var odd: List<String> = emptyList()

    /** Own lines that can't be read are never written over. */
    private var unreadable = false

    private val theirs = Theirs(TitleFile.TITLES) { TitleFile.read(it)?.titles }
    private val steam = Theirs(TitleFile.STEAM, TitleFile::games)

    private val mutableState = MutableStateFlow(State())
    val state: StateFlow<State> = mutableState

    init {
        try {
            if (own.exists()) keep(TitleFile.read(own.readText()))
        } catch (e: IOException) {
            Timber.w(e, "The saved titles could not be read")
            unreadable = true
        }
    }

    private fun keep(saved: TitleFile.Content?) {
        unreadable = saved == null
        odd = saved?.odd.orEmpty()
        saved?.titles.orEmpty().sortedBy { it.changedAt }.forEach { mine[it.key] = it }
    }

    private val name get() = "${TitleFile.TITLES}-${device.id()}.jsonl"

    /** Brings this phone and the shared folder up to date with each other. */
    @Synchronized
    fun refresh() {
        try {
            shared()?.let(::exchange) ?: run {
                theirs.forget()
                steam.forget()
            }
        } catch (e: IOException) {
            // Not there yet, or away: what is known stays, and is written next time.
            Timber.i(e, "The shared titles could not be used")
        } catch (e: SecurityException) {
            Timber.w(e, "The shared folder may not be used any more")
        }
        mutableState.value = State(
            winners().values.filter { !it.removed }
                .sortedWith(compareBy({ it.name.lowercase() }, { it.year }, { it.format })),
            steam.all.values.flatten().distinctBy { it.appId }.sortedBy { it.name.lowercase() }
        )
    }

    private fun exchange(folder: HistoryFolder) {
        val there = folder.files()
        theirs.read(folder, there, name)
        steam.read(folder, there)
        if (unreadable || (mine.isEmpty() && odd.isEmpty())) return
        val text = TitleFile.text(device, mine.values, odd)
        if (there.none { it.name == name } || folder.read(name) != text) folder.replace(name, text)
    }

    /** What counts for each title: its last change; at the same moment, the one that keeps it. */
    private fun winners(): Map<String, Title> {
        val all = mine.values.map { it to name } +
            theirs.all.flatMap { (file, titles) -> titles.map { it to file } }
        val order = compareBy<Pair<Title, String>>(
            { it.first.changedAt },
            { !it.first.removed },
            { it.second }
        )
        return all.groupBy { it.first.key }.mapValues { (_, lines) -> lines.maxWith(order).first }
    }

    @Synchronized
    @Throws(IOException::class)
    fun own(title: Title) = put(listOf(changed(winners(), title.copy(removed = false))))

    @Synchronized
    @Throws(IOException::class)
    fun disown(title: Title) = put(listOf(changed(winners(), title.copy(removed = true))))

    /** Adds what a backup held, from when it was added then. */
    @Synchronized
    @Throws(IOException::class)
    fun bring(added: List<Title>) {
        val before = winners()
        put(
            added.map { title ->
                val line = changed(before, title.copy(removed = false))
                line.copy(addedAt = title.addedAt.takeIf { it > 0 } ?: line.addedAt)
            }
        )
    }

    /** Puts [new] in the place of [old]: with another name, year or format it is another one. */
    @Synchronized
    @Throws(IOException::class)
    fun correct(old: Title, new: Title) {
        val before = winners()
        val same = old.name == new.name && old.year == new.year
        val line = new.copy(
            addedAt = old.addedAt,
            changedAt = maxOf(now(), (before[new.key]?.changedAt ?: 0) + 1),
            removed = false,
            // What was looked up belongs to the name it was looked up for.
            line = old.line?.takeIf { same }
        )
        val gone = changed(before, old.copy(removed = true)).takeIf { old.key != new.key }
        put(listOfNotNull(gone, line))
    }

    private fun changed(before: Map<String, Title>, title: Title): Title {
        val last = before[title.key]
        val time = now()
        return title.copy(
            barcode = title.barcode ?: last?.barcode,
            addedAt = last?.takeIf { !it.removed }?.addedAt ?: time,
            changedAt = maxOf(time, (last?.changedAt ?: 0) + 1),
            line = last?.line ?: title.line
        )
    }

    private fun put(changed: List<Title>) {
        if (unreadable) throw IOException("The saved titles could not be read")
        val lines = changed.associate { it.key to it.copy(line = TitleFile.written(it)) }
        val next = File(own.path + ".tmp")
        own.parentFile?.mkdirs()
        next.writeText(TitleFile.text(device, (mine + lines).values, odd))
        Files.move(next.toPath(), own.toPath(), StandardCopyOption.REPLACE_EXISTING)
        mine.putAll(lines)
        refresh()
    }
}
