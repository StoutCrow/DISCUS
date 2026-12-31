/*
 * LocalStarsMigrationRunner.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import android.content.SharedPreferences
import androidx.core.content.edit
import org.moire.ultrasonic.data.LocalStars
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.overlay.OverlayDao

/**
 * Runs [LocalStarsMigration] once per install, off the main thread (call it from a coroutine on
 * Dispatchers.IO after Koin started). The done flag is only set when a run could have found
 * the files: with old stars but an empty SD catalog (a fresh install before the first scan)
 * it waits for the next start. Old stars stay in the old store, so the display fallback keeps
 * working for any star that could not be moved.
 */
class LocalStarsMigrationRunner(
    private val legacyIds: () -> Set<String>,
    private val catalogCount: () -> Int,
    private val migrate: () -> Int,
    private val isDone: () -> Boolean,
    private val markDone: () -> Unit
) {
    enum class Outcome { ALREADY_DONE, NOTHING_TO_MOVE, WAITING_FOR_CATALOG, MIGRATED }

    fun run(): Outcome {
        if (isDone()) return Outcome.ALREADY_DONE
        if (legacyIds().none { isSdTrackId(it) }) {
            markDone()
            return Outcome.NOTHING_TO_MOVE
        }
        if (catalogCount() == 0) return Outcome.WAITING_FOR_CATALOG
        migrate()
        markDone()
        return Outcome.MIGRATED
    }

    companion object {
        const val KEY_DONE = "localStarsMigrated"

        fun create(
            stars: LocalStars,
            sd: SdCardLibraryDao,
            overlay: OverlayDao,
            resolver: TrackKeyResolver,
            prefs: SharedPreferences
        ): LocalStarsMigrationRunner {
            val legacy = object : LegacyStars {
                override fun ids(): Set<String> = stars.ids()
                override fun remove(id: String) = stars.set(id, false)
            }
            val migration = LocalStarsMigration(legacy, sd, overlay, resolver)
            return LocalStarsMigrationRunner(
                legacyIds = { stars.ids() },
                catalogCount = { sd.count() },
                migrate = { migration.run(removeMigrated = false) },
                isDone = { prefs.getBoolean(KEY_DONE, false) },
                markDone = { prefs.edit { putBoolean(KEY_DONE, true) } }
            )
        }
    }
}
