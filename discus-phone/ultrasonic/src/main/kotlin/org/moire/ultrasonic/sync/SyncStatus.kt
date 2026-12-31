/*
 * SyncStatus.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.sync

import androidx.annotation.StringRes
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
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
data class SyncStep(val stage: SyncStage, val done: Int = 0, val total: Int = 0) {
    /** Completion percentage in `0..100`, or null when [total] is unknown. */
    val percent: Int?
        get() = if (total > 0) ((done * 100L) / total).toInt().coerceIn(0, 100) else null
}

/** Details of a failed sync run so the UI can show an error and offer retry. */
data class SyncFailure(
    val job: SyncJob,
    val message: String,
    val at: Long = System.currentTimeMillis()
)

/** How far the running syncs are, told by the syncs themselves and shown by the main screen. */
object SyncStatus {
    private val running = MutableStateFlow(emptyMap<SyncJob, SyncStep>())
    private val mutableLastSyncedAt = MutableStateFlow<Long?>(null)
    private val mutableLastError = MutableStateFlow<SyncFailure?>(null)

    val current: SyncStep? get() = first(running.value)
    val steps: Flow<SyncStep?> = running.map(::first).distinctUntilChanged()
    val lastSyncedAt: StateFlow<Long?> = mutableLastSyncedAt.asStateFlow()
    val lastError: StateFlow<SyncFailure?> = mutableLastError.asStateFlow()

    private fun first(all: Map<SyncJob, SyncStep>) = SyncJob.entries.firstNotNullOfOrNull(all::get)

    fun show(stage: SyncStage, done: Int = 0, total: Int = 0) {
        clearFailure(stage.job)
        running.update { it + (stage.job to SyncStep(stage, done, total)) }
    }

    fun end(job: SyncJob) = running.update { it - job }

    fun markSynced(at: Long = System.currentTimeMillis()) {
        mutableLastSyncedAt.value = at
    }

    fun fail(job: SyncJob, message: String) {
        mutableLastError.value = SyncFailure(job, message)
    }

    fun clearFailure(job: SyncJob? = null) {
        mutableLastError.update { current ->
            if (job == null || current?.job == job) null else current
        }
    }

    /** Runs [block] and takes its steps away afterwards, recording completion or failure. */
    inline fun <T> during(job: SyncJob, block: () -> T): T {
        clearFailure(job)
        return try {
            block().also { markSynced() }
        } catch (t: Throwable) {
            if (t !is CancellationException) {
                fail(job, t.message?.takeIf { it.isNotBlank() } ?: t::class.simpleName.orEmpty())
            }
            throw t
        } finally {
            end(job)
        }
    }
}
