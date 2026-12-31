/*
 * MadeListPage.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.res.Resources
import android.graphics.Bitmap
import androidx.media3.common.Player
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withTimeoutOrNull
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.FoundList
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.TapeDeck
import org.moire.ultrasonic.util.SongText

/** The page of a mixtape, with its two sides, or of a playlist that Disctop made. */
internal class MadeListPage(private val found: FoundList, private val picture: Bitmap?) {
    val songs get() = found.songs

    /** Where side B starts among the songs. */
    val sideB get() = found.sideA.size

    fun rows(header: PageHeader, resources: Resources): List<Identifiable> {
        val tape = found.list.tape
        val missing = found.missing.takeIf { it > 0 }
            ?.let { resources.getQuantityString(R.plurals.tape_missing, it, it) }
        val details = listOfNotNull(
            SongText.line(
                tape?.let { resources.getString(R.string.tape_minutes, it.minutes) },
                header.details
            ),
            missing
        )
        val top = header.copy(
            subtitle = tape?.note?.ifEmpty { null },
            details = details.joinToString("\n"),
            picture = picture
        )
        if (tape == null) return listOf(top) + found.songs
        val sides = listOf(
            side(resources, R.string.tape_side_a, found.sideA, null),
            side(resources, R.string.tape_side_b, found.sideB, R.string.tape_play_side_b)
        )
        return listOf(top) + sides.flatten()
    }

    private fun side(resources: Resources, title: Int, songs: List<Track>, action: Int?) =
        if (songs.isEmpty()) {
            emptyList()
        } else {
            val length = songs.sumOf { (it.duration ?: 0).toLong() }
            listOf(Section(title, SongText.length(resources, length).orEmpty(), action)) + songs
        }

    /** A tape runs from its first song to its last, and the cassette deck knows it. */
    suspend fun putIn(playback: PlaybackRepository) {
        if (found.list.tape == null) return
        TapeDeck.put(found)
        playback.setShuffleModeEnabled(false)
        playback.setRepeatMode(Player.REPEAT_MODE_OFF)
        // New songs are mixed as long as the queue still looks shuffled.
        withTimeoutOrNull(SETTLE_MS) { playback.snapshot.first { !it.shuffleModeEnabled } }
    }

    private companion object {
        const val SETTLE_MS = 2_000L
    }
}
