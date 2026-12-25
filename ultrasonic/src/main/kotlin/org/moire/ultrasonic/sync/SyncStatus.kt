/*
 * SyncStatus.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.sync

import androidx.annotation.StringRes
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import org.moire.ultrasonic.R

/** What can run at the same time. The first one that runs is the one that is shown. */
enum class SyncJob { SERVER, CARD, TAGS }

enum class SyncStage(val job: SyncJob, @param:StringRes val label: Int) {
    ALBUMS(SyncJob.SERVER, R.string.sync_stage_albums),
    PLAYLISTS(SyncJob.SERVER, R.string.sync_stage_playlists),
    RATINGS(SyncJob.SERVER, R.string.sync_stage_ratings),
    CARD(SyncJob.CARD, R.string.sync_stage_card),
    TAGS(SyncJob.TAGS, R.string.sync_stage_tags)
}

/** [total] is 0 when nobody knows how much there is. */
data class SyncStep(val stage: SyncStage, val done: Int = 0, val total: Int = 0)

/** How far the running syncs are, told by the syncs themselves and shown by the main screen. */
object SyncStatus {
    private val running = MutableStateFlow(emptyMap<SyncJob, SyncStep>())

    val current: SyncStep? get() = first(running.value)
    val steps: Flow<SyncStep?> = running.map(::first).distinctUntilChanged()

    private fun first(all: Map<SyncJob, SyncStep>) = SyncJob.entries.firstNotNullOfOrNull(all::get)

    fun show(stage: SyncStage, done: Int = 0, total: Int = 0) =
        running.update { it + (stage.job to SyncStep(stage, done, total)) }

    fun end(job: SyncJob) = running.update { it - job }

    /** Runs [block] and takes its steps away afterwards, also when it fails. */
    inline fun <T> during(job: SyncJob, block: () -> T): T = try {
        block()
    } finally {
        end(job)
    }
}
