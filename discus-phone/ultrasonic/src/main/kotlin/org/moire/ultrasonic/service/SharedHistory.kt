/*
 * SharedHistory.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.os.Build
import java.io.IOException
import java.util.UUID
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.StringSetting
import timber.log.Timber

/** A folder that something else, such as Syncthing, keeps the same on all devices. */
interface HistoryFolder {
    class Entry(val name: String, val size: Long, val changedAt: Long)

    /** As the user knows it. */
    val name: String

    @Throws(IOException::class)
    fun files(): List<Entry>

    @Throws(IOException::class)
    fun read(file: String): String

    @Throws(IOException::class)
    fun bytes(file: String): ByteArray = read(file).encodeToByteArray()

    /** Makes the file if there is none; [append] adds to its end, else it is replaced. */
    @Throws(IOException::class)
    fun write(file: String, text: String, append: Boolean)

    /** Puts [text] in the file's place, so that no device gets half of it where that can be. */
    @Throws(IOException::class)
    fun replace(file: String, text: String) = write(file, text, append = false)
}

/** Which folder it is, and by what name the other devices know this one. */
object HistorySharing {
    var folder by StringSetting("history_folder")
    private var id by StringSetting("history_device")

    val device: String
        get() = id.ifEmpty { UUID.randomUUID().toString().also { id = it } }
}

/**
 * Puts this phone's plays in a shared folder and reads those of the other devices there. The
 * plays of others are only shown: each device reports its own to the server, so none counts twice.
 */
@OptIn(ExperimentalCoroutinesApi::class)
class SharedHistory(
    private val dao: OverlayDao,
    private val folder: () -> HistoryFolder?,
    private val device: () -> String = HistorySharing::device,
    private val deviceName: String = Build.MODEL.orEmpty(),
    dispatcher: CoroutineDispatcher = Dispatchers.IO.limitedParallelism(1)
) : CoroutineScope by CoroutinePatterns.loggingScope(dispatcher) {
    /** [folder] is null when nothing is shared; [failed] when it could not be used last time. */
    data class State(
        val folder: String? = null,
        val devices: List<String> = emptyList(),
        val plays: List<PlayRow> = emptyList(),
        val failed: Boolean = false
    )

    private class Read(val entry: HistoryFolder.Entry, val file: HistoryFile)

    private val mutableState = MutableStateFlow(State())
    val state: StateFlow<State> = mutableState

    private val others = HashMap<String, Read>()

    /** What this phone's file holds, by start; null until it was read. */
    private var written: MutableMap<Long, Long>? = null

    /** To be called after a play was stored: only adds it to this phone's file. */
    fun onPlayed() = work { push(it) }

    /** Brings the folder and this phone up to date with each other. */
    fun refresh() = work {
        written = null
        push(it)
        pull(it)
    }

    private fun work(block: (HistoryFolder) -> Unit) = launch {
        val shared = folder()
        if (shared == null) {
            others.clear()
            written = null
            mutableState.value = State()
            return@launch
        }
        val failed = try {
            block(shared)
            false
        } catch (e: IOException) {
            Timber.w(e, "The shared history could not be used")
            true
        } catch (e: SecurityException) {
            Timber.w(e, "The shared history may not be used any more")
            true
        }
        val files = others.values.map { it.file }.distinctBy { it.device }
        mutableState.value = State(
            shared.name,
            files.map { it.name }.filter { it.isNotBlank() },
            onlyTheirs(files),
            failed
        )
    }

    /** A restored backup can put a play in two files: it counts once, and here if it is here. */
    private fun onlyTheirs(files: List<HistoryFile>): List<PlayRow> {
        fun play(row: PlayRow) = row.startedAt to row.title
        val here = dao.allPlays().mapTo(HashSet(), ::play)
        return files.flatMap { it.plays }.distinctBy(::play).filter { play(it) !in here }
    }

    /** Without the plays of a backup that the device they were made on still shares itself. */
    private fun ofThisPhone(shared: HistoryFolder): List<PlayRow> {
        val all = dao.allPlays()
        if (all.none { it.serverId == HistoryFile.RESTORED }) return all
        if (others.isEmpty()) pull(shared)
        val theirs = others.values.flatMap { it.file.plays }
            .mapTo(HashSet()) { it.startedAt to it.title }
        return all.filter {
            it.serverId != HistoryFile.RESTORED || it.startedAt to it.title !in theirs
        }
    }

    private fun push(shared: HistoryFolder) {
        val mine = ofThisPhone(shared)
        val file = HistoryFile.nameOf(device())
        val known = written ?: readOwn(shared, file)
        val here = mine.mapTo(HashSet()) { it.startedAt }
        if (known == null || known.keys.any { it !in here }) {
            // The first time, or after the history was cleared.
            val all = HistoryFile.header(device(), deviceName) +
                mine.joinToString("", transform = HistoryFile::line)
            written = null
            shared.write(file, all, append = false)
            written = mine.associateTo(HashMap()) { it.startedAt to it.playedMs }
            return
        }
        written = known
        val new = mine.filter { known[it.startedAt] != it.playedMs }
        if (new.isEmpty()) return
        // Should this fail halfway, the file is read again next time.
        written = null
        shared.write(file, new.joinToString("", transform = HistoryFile::line), append = true)
        new.forEach { known[it.startedAt] = it.playedMs }
        written = known
    }

    private fun readOwn(shared: HistoryFolder, file: String): MutableMap<Long, Long>? {
        if (shared.files().none { it.name == file }) return null
        val text = shared.read(file)
        // A line that was cut off would swallow the next one.
        if (!text.endsWith("\n")) return null
        return HistoryFile.parse(text)?.plays?.associateTo(HashMap()) {
            it.startedAt to it.playedMs
        }
    }

    private fun pull(shared: HistoryFolder) {
        val own = device()
        val files = shared.files()
            .filter { HistoryFile.isHistory(it.name) && it.name != HistoryFile.nameOf(own) }
        others.keys.retainAll(files.mapTo(HashSet()) { it.name })
        files.forEach { entry ->
            val last = others[entry.name]?.entry
            if (last?.size == entry.size && last.changedAt == entry.changedAt) return@forEach
            // One that can't be read now keeps the plays it had.
            val read = HistoryFile.parse(shared.read(entry.name))?.takeIf { it.device != own }
            if (read != null) others[entry.name] = Read(entry, read)
        }
    }
}
