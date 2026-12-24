/*
 * AppUpdates.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.io.IOException
import java.io.InputStream
import java.security.MessageDigest
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONException
import org.json.JSONObject
import timber.log.Timber

/** Where the PC puts new versions. */
interface UpdateFolder {
    fun read(file: String): String?

    /** Null when it is not there. */
    fun size(file: String): Long?
    fun open(file: String): InputStream?
}

/** A version of Discus that lies ready in the folder. [builtAt] is in seconds. */
data class AppUpdate(val file: String, val builtAt: Long, val size: Long, val sha256: String) {
    companion object {
        fun parse(text: String): AppUpdate? = try {
            val json = JSONObject(text)
            AppUpdate(
                json.getString("file"),
                json.getLong("builtAt"),
                json.getLong("size"),
                json.getString("sha256")
            )
        } catch (broken: JSONException) {
            Timber.i(broken, "Can't read the update's details")
            null
        }
    }
}

/**
 * Finds a newer Discus in the folder that Syncthing keeps the same on the phone and the PC. It
 * comes in pieces, so it only counts once the whole file is there. Android itself checks at the
 * install that it is signed like this one.
 */
class AppUpdates(
    private val installed: Long,
    private val folder: () -> UpdateFolder?,
    private val dispatcher: CoroutineDispatcher = Dispatchers.IO
) {
    private val mutableReady = MutableStateFlow<AppUpdate?>(null)
    val ready: StateFlow<AppUpdate?> = mutableReady

    private val looking = Mutex()

    suspend fun look() = looking.withLock {
        mutableReady.value = withContext(dispatcher) {
            try {
                find()
            } catch (gone: IOException) {
                Timber.i(gone, "Can't look for updates")
                null
            } catch (refused: SecurityException) {
                Timber.i(refused, "The folder is not shared with Discus any more")
                null
            }
        }
    }

    private fun find(): AppUpdate? {
        // A build that does not know its own age can't tell what is newer.
        val place = folder().takeIf { installed > 0 }
        val update = place?.read(DETAILS)?.let(AppUpdate::parse)?.takeIf { it.builtAt > installed }
        return update?.takeIf { it == ready.value || isWhole(place, it) }
    }

    private fun isWhole(place: UpdateFolder, update: AppUpdate): Boolean {
        if (place.size(update.file) != update.size) return false
        val digest = MessageDigest.getInstance("SHA-256")
        val stream = place.open(update.file) ?: return false
        stream.use {
            val buffer = ByteArray(BUFFER)
            while (true) {
                val count = it.read(buffer)
                if (count < 0) break
                digest.update(buffer, 0, count)
            }
        }
        val sum = digest.digest().joinToString("") { "%02x".format(it) }
        return sum.equals(update.sha256, ignoreCase = true)
    }

    companion object {
        const val DETAILS = "update.json"
        private const val BUFFER = 64 * 1024
    }
}
