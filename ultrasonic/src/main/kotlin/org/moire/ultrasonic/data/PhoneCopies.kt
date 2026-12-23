/*
 * PhoneCopies.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.data

import androidx.core.content.edit
import java.io.File
import kotlin.math.abs
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.BooleanSetting
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.Storage

/** Settings > Play the phone's file first. */
object PhoneFirst {
    var on by BooleanSetting("phone_first", true)
}

/** The songs the user picked a version of; all others follow [PhoneFirst]. */
object VersionChoice {
    private const val SERVER = "versions_server"
    private const val PHONE = "versions_phone"

    private fun keys(set: String): Set<String> =
        Settings.preferences.getStringSet(set, null).orEmpty()

    /** A pick that is what plays anyway is not kept, so the song goes on following the setting. */
    fun choose(key: String, phone: Boolean) = Settings.preferences.edit {
        val exception = phone != PhoneFirst.on
        putStringSet(PHONE, if (phone && exception) keys(PHONE) + key else keys(PHONE) - key)
        putStringSet(SERVER, if (!phone && exception) keys(SERVER) + key else keys(SERVER) - key)
    }

    fun prefersPhone(key: String): Boolean = when (key) {
        in keys(SERVER) -> false
        in keys(PHONE) -> true
        else -> PhoneFirst.on
    }
}

/**
 * Finds the file on the phone that holds the same song as a server track. The song stays the
 * server's (stars, play counts and the queue use its id); only the sound comes from the phone.
 */
class PhoneCopies(
    private val dao: SdCardLibraryDao,
    private val scans: () -> Boolean = { Settings.scanSdCardEnabled },
    private val offline: () -> Boolean = { false },
    private val prefersPhone: (key: String) -> Boolean = VersionChoice::prefersPhone
) {
    /** Without the server there is nothing to pick: the phone's version plays. */
    val canPick: Boolean get() = !offline()

    fun usesPhone(key: String): Boolean = offline() || prefersPhone(key)

    /** The path of the phone's copy, or null when there is none or the server's is to play. */
    fun find(track: Track): String? = find(keyOf(track))

    /** [key] is made by [keyOf]. Reads the database: call it off the main thread. */
    fun find(key: String): String? = if (usesPhone(key)) copy(key)?.path else null

    /** The phone's copy, whichever version plays. Reads the database. */
    fun copy(key: String): SdCardTrackEntry? {
        val parts = key.split('\n')
        if (parts.size != KEY_PARTS || !scans()) return null
        val duration = parts[0].toIntOrNull()
        val (artist, album, title) = parts.drop(1)
        if (duration == null || title.isEmpty()) return null
        return sdOrServer(null) {
            dao.tracksByAlbumName(album).firstOrNull {
                it.titleSort == title && it.artistSort == artist &&
                    it.duration.isNear(duration) && File(it.path).canRead()
            }
        }
    }

    // A live or extended version often has the same name; its length tells it apart.
    private fun Int?.isNear(other: Int) = this != null && abs(this - other) <= MAX_DIFFERENCE_S

    companion object {
        private const val KEY_PARTS = 4
        private const val MAX_DIFFERENCE_S = 3

        /** What a track is matched by, as one text that fits in a playback address. */
        fun keyOf(track: Track): String = (
            listOf("${track.duration}") + listOf(track.artist, track.album, track.title)
                .map { sortKey(it).replace('\n', ' ') }
            ).joinToString("\n")
    }
}

/**
 * The song in a form that plays without the server: its download, or as it is when the phone's
 * own files hold it. Null when it is on neither. Reads the database.
 */
fun ActiveServerProvider.offlineCopy(track: Track, copies: PhoneCopies): Track? {
    val entry = offlineMetaDatabase.localMediaCatalogDao().get(track.serverId, track.id)
    if (entry != null && entry.complete && Storage.isPathExists(entry.localPath)) {
        return track.copy(path = entry.localPath)
    }
    return track.takeIf { copies.find(it) != null }
}
