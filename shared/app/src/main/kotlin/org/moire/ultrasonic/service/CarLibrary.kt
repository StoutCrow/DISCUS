/*
 * CarLibrary.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import org.moire.ultrasonic.data.PhoneContent
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.domain.Track

/** What a car sees next to the server's lists: the songs on this phone, and one search. */
class CarLibrary(
    val unified: UnifiedLibraryRepository,
    val phone: PhoneContent,
    private val taste: () -> TasteBook = { TasteBook() },
    private val songs: () -> List<Track>
) {
    /** Any songs at all, for "Shuffle all". */
    fun shuffled(): List<Track> = taste().let { it.shuffled(it.wanted(songs())).take(MANY) }

    /** The songs meant by what was said, or nothing. */
    fun find(query: String): List<Track> =
        if (plain(query).isEmpty()) shuffled() else find(query, songs())

    companion object {
        const val MANY = 500
        private const val BY = " by "
        private val NOT_WORDS = Regex("[^\\p{L}\\p{N}]+")

        private fun plain(text: String?) = sortKey(text).replace(NOT_WORDS, " ").trim()

        /** A song goes on with others by its artist, so that the music does not end after it. */
        fun find(query: String, songs: List<Track>): List<Track> {
            val asked = plain(query)
            if (asked.isEmpty()) return songs.shuffled().take(MANY)
            return exact(asked, songs).ifEmpty {
                val words = asked.split(' ')
                val close = songs.filter { song ->
                    val text = plain("${song.title} ${song.artist} ${song.album}").split(' ')
                    words.all { word -> word in text }
                }
                close.sortedBy { song -> !plain(song.title).startsWith(words.first()) }
            }
        }

        private fun exact(asked: String, songs: List<Track>): List<Track> {
            val theirs = songs.filter { plain(it.artist) == asked }
            if (theirs.isNotEmpty()) return theirs.shuffled()
            val named = named(asked, songs)
            if (named.isNotEmpty() || BY !in asked) return named
            val artist = asked.substringAfterLast(BY)
            return named(
                asked.substringBeforeLast(BY),
                songs.filter { plain(it.artist) == artist }
            )
        }

        /** An album, or else a song. */
        private fun named(name: String, songs: List<Track>): List<Track> =
            inOrder(songs.filter { plain(it.album) == name }).ifEmpty {
                songs.firstOrNull { plain(it.title) == name }?.let { withArtist(it, songs) }
                    .orEmpty()
            }

        private fun withArtist(song: Track, songs: List<Track>) = listOf(song) +
            songs.filter { it != song && sortKey(it.artist) == sortKey(song.artist) }.shuffled()

        private fun inOrder(album: List<Track>) =
            album.sortedWith(compareBy({ it.discNumber ?: 1 }, { it.track ?: 0 }))
    }
}
