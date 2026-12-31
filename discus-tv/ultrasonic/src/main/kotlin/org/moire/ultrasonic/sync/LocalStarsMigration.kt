/*
 * LocalStarsMigration.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.UserTrackState
import org.moire.ultrasonic.data.sdMediaStoreId

/** The old hearts of card songs, keyed by MediaStore id (which changes when the card is re-indexed). */
interface LegacyStars {
    fun ids(): Set<String>

    fun remove(id: String)
}

/**
 * Moves the old `local-sd:<volume>:<mediaStoreId>` stars into the overlay, keyed by the song
 * (tags) with the file path as its link, so they survive a re-index. An id is only removed from
 * the old store (when [removeMigrated]) after its overlay row is written; ids that cannot be
 * resolved to a file now are kept and tried again on the next run.
 */
class LocalStarsMigration(
    private val legacy: LegacyStars,
    private val sd: SdCardLibraryDao,
    private val overlay: OverlayDao,
    private val resolver: TrackKeyResolver,
    private val clock: () -> Long = System::currentTimeMillis
) {
    /** Returns how many stars were moved. */
    fun run(removeMigrated: Boolean = false): Int {
        val wanted = legacy.ids().filter { isSdTrackId(it) }
        val byMediaId = wanted.mapNotNull { id -> sdMediaStoreId(id)?.let { it to id } }
        var moved = 0
        for (chunk in byMediaId.chunked(CHUNK)) {
            val entries = sd.tracksByMediaStoreIds(chunk.map { it.first })
            @Suppress("LoopWithTooManyJumpStatements")
            for ((mediaId, id) in chunk) {
                val volume = id.split(':').getOrNull(1) ?: continue
                val entry =
                    entries.firstOrNull { it.mediaStoreId == mediaId && it.volumeName == volume }
                        ?: continue
                val key = resolver.resolve(
                    TrackIdentity(
                        entry.artist,
                        entry.album,
                        entry.title,
                        entry.duration,
                        null,
                        entry.path
                    ),
                    TrackSource.sd(volume, entry.path)
                ) ?: continue
                val state = overlay.state(key.value) ?: UserTrackState(key.value)
                if (!state.starred) {
                    overlay.upsertState(
                        state.copy(starred = true, starredAt = clock())
                    )
                }
                if (removeMigrated) legacy.remove(id)
                moved++
            }
        }
        return moved
    }

    private companion object {
        const val CHUNK = 500
    }
}
