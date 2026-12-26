/*
 * SharedLines.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.service.HistoryFolder
import timber.log.Timber

/**
 * Something that the user's devices share, each in a file of its own with one on each line.
 * [line] is how it was written, with what this version doesn't know in it.
 */
interface SharedLine {
    val key: String
    val changedAt: Long
    val removed: Boolean
    val line: String?
}

private const val VERSION = 1

/** How the files of one kind are written. */
class LineFile<T : SharedLine>(
    val prefix: String,
    private val read: (String) -> T?,
    /** What is unknown in the line that it had stays. */
    val written: (T) -> String
) {
    /** [odd] are the lines that say nothing to this version; they are kept as they are. */
    class Content<T>(val known: List<T>, val odd: List<String>)

    fun text(device: DiscDevice, all: Collection<T>, odd: List<String> = emptyList()): String {
        val header = JSONObject().put("type", "discus-$prefix").put("version", VERSION)
            .put("device", device.id()).put("name", device.name).toString()
        return (listOf(header) + all.map { it.line ?: written(it) } + odd)
            .joinToString("\n", postfix = "\n")
    }

    /** Null when it isn't such a file, or one of a newer version. */
    fun content(text: String): Content<T>? {
        val (known, odd) = (linesOf(text, prefix) ?: return null)
            .map { it to read(it) }.partition { it.second != null }
        return Content(known.mapNotNull { it.second }, odd.map { it.first })
    }

    fun one(line: String): T? = read(line)
}

internal fun linesOf(text: String, prefix: String): List<String>? {
    val lines = text.removePrefix("\uFEFF").lines()
    val header = parsed(lines.first()) ?: return null
    val isOne = header.optString("type") == "discus-$prefix"
    if (!isOne || header.optInt("version") != VERSION) return null
    return lines.drop(1).filter { it.isNotBlank() }
}

internal fun parsed(line: String): JSONObject? = try {
    JSONObject(line)
} catch (@Suppress("SwallowedException") e: JSONException) {
    null
}

internal fun JSONObject.words(key: String) =
    if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }

internal fun JSONObject.minutes() = optLong("minutes").coerceIn(0, MOST_MINUTES)

internal fun JSONObject.orWithout(key: String, value: Any?) =
    apply { if (value == null) remove(key) else put(key, value) }

/** Two hundred years; more is a mistake, and could not be added up. */
private const val MOST_MINUTES = 100_000_000L

/** The files of one kind that other devices share; only those that changed are read again. */
internal class Theirs<T : Any>(private val prefix: String, private val parse: (String) -> T?) {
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

/** This phone's own lines of one kind, kept in [own], and those of the other devices. Blocks. */
internal class SharedLines<T : SharedLine>(
    private val file: LineFile<T>,
    private val own: File,
    private val device: DiscDevice
) {
    private val mine = LinkedHashMap<String, T>()
    private var odd: List<String> = emptyList()
    private val theirs = Theirs(file.prefix) { file.content(it)?.known }

    /** Own lines that can't be read are never written over. */
    private var unreadable = false

    init {
        try {
            if (own.exists()) keep(file.content(own.readText()))
        } catch (e: IOException) {
            Timber.w(e, "The saved %s could not be read", file.prefix)
            unreadable = true
        }
    }

    private fun keep(saved: LineFile.Content<T>?) {
        unreadable = saved == null
        odd = saved?.odd.orEmpty()
        saved?.known.orEmpty().sortedBy { it.changedAt }.forEach { mine[it.key] = it }
    }

    private val name get() = "${file.prefix}-${device.id()}.jsonl"

    /** What counts for each: its last change; at the same moment, the one that keeps it. */
    fun winners(): Map<String, T> {
        val all = mine.values.map { it to name } +
            theirs.all.flatMap { (file, lines) -> lines.map { it to file } }
        val order = compareBy<Pair<T, String>>(
            { it.first.changedAt },
            { !it.first.removed },
            { it.second }
        )
        return all.groupBy { it.first.key }.mapValues { (_, lines) -> lines.maxWith(order).first }
    }

    @Throws(IOException::class)
    fun exchange(folder: HistoryFolder, there: List<HistoryFolder.Entry>) {
        theirs.read(folder, there, name)
        if (unreadable || (mine.isEmpty() && odd.isEmpty())) return
        val text = file.text(device, mine.values, odd)
        if (there.none { it.name == name } || folder.read(name) != text) folder.replace(name, text)
    }

    fun forgetOthers() = theirs.forget()

    /** [copy] gives a line its text. */
    @Throws(IOException::class)
    fun save(changed: List<T>, copy: (T, String) -> T) {
        if (unreadable) throw IOException("The saved ${file.prefix} could not be read")
        if (changed.isEmpty()) return
        val lines = changed.associate { it.key to copy(it, file.written(it)) }
        val next = File(own.path + ".tmp")
        own.parentFile?.mkdirs()
        next.writeText(file.text(device, (mine + lines).values, odd))
        Files.move(next.toPath(), own.toPath(), StandardCopyOption.REPLACE_EXISTING)
        mine.putAll(lines)
    }
}
