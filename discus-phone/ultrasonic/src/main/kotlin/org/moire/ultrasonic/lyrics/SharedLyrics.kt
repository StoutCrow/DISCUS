/*
 * SharedLyrics.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import java.security.MessageDigest
import java.util.Locale
import org.moire.ultrasonic.domain.Track

/** A name for the song's lyrics file, by what it is called. Discus Desktop uses the same. */
internal fun lyricsKey(track: Track, seconds: Int? = track.duration): String {
    val name = listOf(track.artist, track.title, track.album, seconds)
        .joinToString("\n") { it?.toString().orEmpty() }
    val hash = MessageDigest.getInstance("SHA-256").digest(name.toByteArray())
    return hash.joinToString("") { "%02x".format(it) }
}

/**
 * Word times that Discus Desktop found and put in DiscusEdits/lyrics, one LRC file per song.
 * This app only reads them. [read] gives the text of a file there, or null.
 */
class SharedLyrics(private val read: (String) -> String?) {
    fun find(track: Track): LyricsDoc? = parse(textFor(track))

    /** Only what the user timed by hand in Disctop, which wins over every other source. */
    fun timedByHand(track: Track): LyricsDoc? =
        parse(textFor(track)?.takeIf { it.trimStart(BOM).startsWith(BY_HAND) })

    private fun textFor(track: Track): String? {
        val seconds = track.duration ?: return null
        // A server and a card can round the length of a song differently.
        return sequenceOf(seconds, seconds - 1, seconds + 1)
            .mapNotNull { read(lyricsKey(track, it).uppercase(Locale.ROOT) + ".lrc") }
            .firstOrNull()
    }

    private fun parse(text: String?): LyricsDoc? = text
        // Marked when it may belong to another version of the song.
        ?.takeUnless { UNSURE in it }
        ?.let(LrcParser::parse)
        ?.takeIf { it.detail == MOST_DETAIL }

    companion object {
        private const val UNSURE = "[unsure:yes]"
        private const val BY_HAND = "[source:you]"
        private const val BOM = '\uFEFF'
        private const val SHARED = "DiscusEdits"

        /** Goes straight to the file: listing the folder takes long when it holds hundreds. */
        fun fileIn(tree: Uri, file: String): Uri {
            val picked = DocumentsContract.getTreeDocumentId(tree)
            val shared = when {
                picked.substringAfterLast(':').substringAfterLast('/') == SHARED -> picked
                picked.endsWith(':') -> picked + SHARED
                else -> "$picked/$SHARED"
            }
            return DocumentsContract.buildDocumentUriUsingTree(tree, "$shared/lyrics/$file")
        }

        /** Null when it is not there, which Android tells in more than one way. */
        @Suppress("TooGenericExceptionCaught", "SwallowedException")
        fun read(context: Context, tree: Uri, file: String): String? = try {
            context.contentResolver.openInputStream(fileIn(tree, file))
                ?.use { it.readBytes().decodeToString() }
        } catch (e: Exception) {
            null
        }
    }
}
