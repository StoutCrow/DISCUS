/*
 * OnlineLyrics.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import java.io.File
import java.io.IOException
import java.security.MessageDigest
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.StringSetting

/** Settings > Find lyrics online. */
object OnlineLyricsSettings {
    const val KEY = "lyrics_online"
    const val ASK = "ask"
    const val ON = "on"
    const val OFF = "off"

    /** [ASK]: only for a song the user asks about; [ON]: whenever better lyrics may exist. */
    var mode by StringSetting(KEY, ASK)
}

/**
 * Lyrics found online, kept as one small LRC file per song in [folder] on this phone. Nothing
 * is written to the server or into the music files. An empty file means "searched, none found".
 */
class OnlineLyrics(
    private val folder: File,
    private val lrcLib: LrcLib,
    private val now: () -> Long = System::currentTimeMillis
) {
    fun saved(track: Track): LyricsDoc? = fileOf(track).takeIf { it.exists() }
        ?.let { LrcParser.parse(it.readText()) }?.takeUnless { it.isEmpty }

    /** True when a search now could tell something the last one did not. */
    fun worthSearching(track: Track): Boolean =
        now() - fileOf(track).lastModified() > SEARCH_AGAIN_MS

    /** Searches, saves the result and returns it; null when there are none. */
    @Throws(IOException::class)
    fun search(track: Track): LyricsDoc? {
        val text = lrcLib.find(track)
        // A song that had lyrics before keeps them when the site no longer does.
        if (text != null || saved(track) == null) {
            folder.mkdirs()
            fileOf(track).writeText(text.orEmpty())
        }
        return saved(track)
    }

    // By what the song is called, so the same song from the server and from a card share one.
    private fun fileOf(track: Track): File {
        val name = listOf(track.artist, track.title, track.album, track.duration).joinToString("\n")
        val hash = MessageDigest.getInstance("SHA-256").digest(name.toByteArray())
        return File(folder, hash.joinToString("") { "%02x".format(it) } + ".lrc")
    }

    private companion object {
        const val SEARCH_AGAIN_MS = 14L * 24 * 60 * 60 * 1000
    }
}
