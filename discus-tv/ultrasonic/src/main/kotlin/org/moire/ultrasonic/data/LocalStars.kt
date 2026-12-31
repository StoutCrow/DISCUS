/*
 * LocalStars.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data

import android.content.SharedPreferences
import androidx.core.content.edit
import org.moire.ultrasonic.util.Settings

/**
 * Stars for SD-card tracks. The server knows nothing about these files, so their stars are
 * kept on the device. They live outside the SD catalog, because a rescan replaces its rows.
 */
class LocalStars(private val prefs: () -> SharedPreferences = { Settings.preferences }) {
    fun ids(): Set<String> = prefs().getStringSet(KEY, emptySet()).orEmpty()

    fun isStarred(id: String): Boolean = id in ids()

    @Synchronized
    fun set(id: String, starred: Boolean) {
        val updated = if (starred) ids() + id else ids() - id
        prefs().edit { putStringSet(KEY, updated) }
    }

    private companion object {
        const val KEY = "sdStarredTracks"
    }
}
