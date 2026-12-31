/*
 * SdOverlayStates.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data

import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.UserTrackState

/**
 * Reads the user's stars and ratings of SD-card files from the overlay, in batches (never one
 * query per row). Files are found by path, which is how the overlay links them, so the
 * answer survives a re-index of the card. Blocking: call off the main thread.
 */
class SdOverlayStates(private val overlay: OverlayDao) {
    /** The overlay state of each file path that has one. */
    fun byPath(paths: Collection<String>): Map<String, UserTrackState> {
        val result = HashMap<String, UserTrackState>()
        for (chunk in paths.distinct().chunked(CHUNK)) {
            val links = overlay.sdLinksByPaths(chunk)
            if (links.isEmpty()) continue
            val states = overlay.statesOf(links.map { it.trackKey }.distinct())
                .associateBy { it.trackKey }
            for (link in links) {
                states[link.trackKey]?.let { result[link.sourceTrackId] = it }
            }
        }
        return result
    }

    /** The file paths of every SD file the overlay has starred. */
    fun starredPaths(): Set<String> {
        val starred = overlay.starredStates().map { it.trackKey }
        return starred.chunked(CHUNK)
            .flatMap { overlay.sdLinksOfKeys(it) }
            .map { it.sourceTrackId }
            .toSet()
    }

    private companion object {
        const val CHUNK = 400
    }
}
