/*
 * TruckStore.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.truck

import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import timber.log.Timber

/**
 * What the phone knows of one pick. [songs] is what the server last gave, [own] those of them that
 * are the user's own copies, [refused] those that the user deleted.
 */
data class TruckItem(
    val kind: String,
    val id: String,
    val name: String,
    val artist: String? = null,
    val changedAt: Long = 0,
    val songs: List<String> = emptyList(),
    val own: Set<String> = emptySet(),
    val refused: Set<String> = emptySet(),
    val readAt: Long = 0,
    val notFound: Boolean = false,
    val removed: Boolean = false
) {
    val key get() = "$kind:$id"
}

/**
 * Remembers the truck list between checks. [held] are the songs that it downloaded: only these does
 * it ever delete. All calls block for a moment.
 */
class TruckStore(private val file: File) {
    private val held = LinkedHashSet<String>()
    private val items = LinkedHashMap<String, TruckItem>()
    private val files = LinkedHashMap<String, String>()

    /** The server that the ids belong to; 0 before there is one. */
    var server = 0
        private set

    init {
        try {
            if (file.exists()) read(JSONObject(file.readText()))
        } catch (e: IOException) {
            Timber.w(e, "The truck list could not be read")
        } catch (e: JSONException) {
            Timber.w(e, "The truck list could not be read")
        }
    }

    private fun read(json: JSONObject) {
        server = json.optInt("server")
        held += json.strings("held")
        json.optJSONObject("files")?.let { all ->
            all.keys().forEach { files[it] = all.getString(it) }
        }
        val saved = json.optJSONArray("items") ?: return
        for (i in 0 until saved.length()) {
            itemOf(saved.getJSONObject(i)).let { items[it.key] = it }
        }
    }

    private fun itemOf(json: JSONObject) = TruckItem(
        json.getString("kind"),
        json.getString("id"),
        json.optString("name"),
        json.optString("artist").takeIf { it.isNotEmpty() },
        json.optLong("changedAt"),
        json.strings("songs"),
        json.strings("own").toSet(),
        json.strings("refused").toSet(),
        json.optLong("readAt"),
        json.optBoolean("notFound"),
        json.optBoolean("removed")
    )

    private fun JSONObject.strings(key: String): List<String> =
        optJSONArray(key)?.let { all -> List(all.length()) { all.getString(it) } }.orEmpty()

    private fun save() {
        val all = items.values.map {
            JSONObject().put("kind", it.kind).put("id", it.id).put("name", it.name)
                .putOpt("artist", it.artist).put("changedAt", it.changedAt)
                .put("songs", JSONArray(it.songs)).put("own", JSONArray(it.own))
                .put("refused", JSONArray(it.refused)).put("readAt", it.readAt)
                .put("notFound", it.notFound).put("removed", it.removed)
        }
        val json = JSONObject().put("server", server).put("held", JSONArray(held))
            .put("files", JSONObject(files as Map<*, *>)).put("items", JSONArray(all))
        try {
            file.parentFile?.mkdirs()
            val next = File(file.path + ".tmp")
            next.writeText(json.toString())
            Files.move(next.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING)
        } catch (e: IOException) {
            Timber.w(e, "The truck list could not be saved")
        }
    }

    @Synchronized
    fun held(): Set<String> = held.toSet()

    @Synchronized
    fun items(): List<TruckItem> = items.values.toList()

    @Synchronized
    fun picks(): List<TruckPick> = TruckPicks.winners(files.values.mapNotNull(TruckPicks::read))

    /** Keeps what was read of a file, for when it is missing or cut off later. */
    @Synchronized
    fun keepFile(name: String, text: String) {
        if (files[name] == text) return
        files[name] = text
        save()
    }

    @Synchronized
    fun put(item: TruckItem) {
        if (items.put(item.key, item) != item) save()
    }

    @Synchronized
    fun forget(keys: Collection<String>) {
        if (items.keys.removeAll(keys.toSet())) save()
    }

    @Synchronized
    fun hold(song: String) {
        if (held.add(song)) save()
    }

    @Synchronized
    fun release(songs: Collection<String>) {
        if (held.removeAll(songs.toSet())) save()
    }

    /** The user deleted [songs]: no pick that has them fetches them again. */
    @Synchronized
    fun refuse(songs: Collection<String>) {
        val gone = songs.toSet()
        val changed = items.values.filter { item -> item.songs.any { it in gone } }
        if (changed.isEmpty() && gone.none { it in held }) return
        changed.forEach {
            val mine = it.songs.filter { song -> song in gone }.toSet()
            items[it.key] = it.copy(refused = it.refused + mine, own = it.own - mine)
        }
        held -= gone
        save()
    }

    /** Starts over with the server [id]. What it downloaded before has to be settled first. */
    @Synchronized
    fun use(id: Int) {
        server = id
        items.clear()
        held.clear()
        save()
    }
}
