/*
 * Posters.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.File
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.data.PasswordCipher
import timber.log.Timber

/**
 * The posters of the user's movies and shows, on this phone only: nothing TMDB says goes in a
 * shared file or a backup, and what it said is thrown away after [KEEP_DAYS] days, because its
 * terms allow six months at most. [private] is a folder that Android does not back up.
 */
class Posters(
    private val site: PosterSite,
    private val private: File,
    private val cipher: PasswordCipher,
    private val now: () -> Long = System::currentTimeMillis
) {
    /** [pictures] is null while posters are off, or not looked up yet. */
    data class State(val isRead: Boolean = false, val pictures: Map<String, File>? = null) {
        fun of(title: Title) = pictures?.get(keyOf(title))
    }

    private class Line(val path: String?, val at: Long)

    private val tokenFile = File(private, "token")
    private val listFile = File(private, "posters.json")
    private val lines = HashMap<String, Line>()
    private val busy = Mutex()
    private val mutableState = MutableStateFlow(State())
    val state: StateFlow<State> = mutableState.asStateFlow()

    private var token = ""
    private var isRead = false

    private fun read() {
        if (isRead) return
        isRead = true
        try {
            if (tokenFile.exists()) token = cipher.decrypt(tokenFile.readText())
            if (listFile.exists()) readList(JSONObject(listFile.readText()))
        } catch (e: IOException) {
            Timber.w(e, "The posters could not be read")
        } catch (e: JSONException) {
            Timber.w(e, "The posters could not be read")
        }
    }

    private fun readList(json: JSONObject) = json.keys().forEach { key ->
        val line = json.getJSONObject(key)
        lines[key] = Line(line.words("path")?.takeIf(PosterSite.PATH::matches), line.getLong("at"))
    }

    private fun show() {
        mutableState.value = State(
            true,
            if (token.isEmpty()) {
                null
            } else {
                lines.mapNotNull { (key, line) ->
                    line.path?.let(::fileOf)?.takeIf { it.exists() }?.let { key to it }
                }.toMap()
            }
        )
    }

    private fun fileOf(path: String) = File(private, path.removePrefix("/"))

    /** Turns posters on; throws when TMDB does not take the [new] token or it can't be kept safe. */
    @Throws(IOException::class)
    suspend fun turnOn(new: String) = withContext(Dispatchers.IO) {
        busy.withLock {
            read()
            site.check(new)
            val hidden = cipher.encrypt(new)
            if (!cipher.isEncrypted(hidden)) throw IOException("No safe place for the token")
            private.mkdirs()
            tokenFile.writeText(hidden)
            token = new
            show()
        }
    }

    /** Forgets the token and everything TMDB said. */
    suspend fun turnOff() = withContext(Dispatchers.IO) {
        busy.withLock {
            private.deleteRecursively()
            token = ""
            lines.clear()
            show()
        }
    }

    /** Shows what is known, then asks for what is missing. */
    suspend fun fill(titles: List<Title>) = withContext(Dispatchers.IO) {
        try {
            busy.withLock {
                read()
                expire()
                show()
            }
            // One at a time, so that turning them off does not wait for all.
            titles.filter { it.kind == TitleKind.MOVIE }.distinctBy(::keyOf).forEach { title ->
                busy.withLock { if (token.isNotEmpty()) ask(title) }
            }
        } catch (e: IOException) {
            // The rest is asked for the next time.
            Timber.i("No more posters now: %s", e.javaClass.simpleName)
        }
    }

    @Throws(IOException::class)
    private fun ask(title: Title) {
        val key = keyOf(title)
        val known = lines[key]
        val again = known == null || (known.path == null && now() - known.at > AGAIN_MS)
        val path = if (again) site.find(title, token) else known?.path
        val file = path?.let(::fileOf)
        val isMissing = file?.exists() == false
        if (!again && !isMissing) return
        if (again) {
            lines[key] = Line(path, now())
            save()
        }
        if (file != null && isMissing) {
            val next = File(file.path + ".tmp")
            next.writeBytes(site.picture(path))
            next.renameTo(file)
        }
        show()
    }

    private fun expire() {
        // A clock that was wrong when a line was written must not keep it for longer.
        val old = lines.filterValues { now() - it.at > KEEP_MS || it.at > now() + DAY_MS }
        if (old.isEmpty()) return
        lines.keys.removeAll(old.keys)
        val used = lines.values.mapNotNullTo(HashSet()) { it.path }
        old.values.mapNotNull { it.path }.filter { it !in used }.forEach { fileOf(it).delete() }
        save()
    }

    @Throws(IOException::class)
    private fun save() {
        val json = JSONObject()
        lines.forEach { (key, line) ->
            json.put(key, JSONObject().putOpt("path", line.path).put("at", line.at))
        }
        listFile.writeText(json.toString())
    }

    companion object {
        private const val KEEP_DAYS = 150L
        private const val AGAIN_DAYS = 30L
        private val DAY_MS = TimeUnit.DAYS.toMillis(1)
        private val KEEP_MS = TimeUnit.DAYS.toMillis(KEEP_DAYS)
        private val AGAIN_MS = TimeUnit.DAYS.toMillis(AGAIN_DAYS)

        private fun keyOf(title: Title) =
            "${if (title.isTv) "tv" else "movie"}|${normed(title.name)}|${title.year ?: ""}"
    }
}
