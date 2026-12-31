/*
 * SyncScheduler.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import android.content.Context
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.koin.core.component.KoinComponent
import org.koin.core.component.inject
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.TrackRef
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.DownloadState
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.tags.FileTagSync
import org.moire.ultrasonic.tags.MediaTagReader
import org.moire.ultrasonic.truck.TruckStore
import org.moire.ultrasonic.util.FeatureId
import org.moire.ultrasonic.util.PowerProfiles
import org.moire.ultrasonic.util.SdCardLibraryScanner
import timber.log.Timber

/** What the constraints of a piece of work are. Pure, so they are tested. */
object SyncConstraints {
    enum class Net { NONE, CONNECTED, UNMETERED }

    /** Server work needs a network (unmetered if Wi-Fi only); the tag scan needs none. All need battery not low. */
    fun network(needsServer: Boolean, wifiOnly: Boolean): Net = when {
        !needsServer -> Net.NONE
        wifiOnly -> Net.UNMETERED
        else -> Net.CONNECTED
    }

    const val PERIOD_HOURS = 6L
}

/** Schedules the workers. All work is unique by name, so repeated calls never pile up. */
object SyncScheduler {
    const val PENDING_OPS = "discus.pendingOps"
    const val PERIODIC = "discus.periodicSync"
    const val TAG_SCAN = "discus.tagScan"
    const val LIBRARY_SYNC = "discus.librarySync"
    const val AUTO_DOWNLOAD = "discus.autoDownload"
    const val KEY_USER = "userStarted"

    private fun constraints(needsServer: Boolean): Constraints {
        val net = when (SyncConstraints.network(needsServer, SyncSettings.wifiOnly)) {
            SyncConstraints.Net.NONE -> NetworkType.NOT_REQUIRED
            SyncConstraints.Net.CONNECTED -> NetworkType.CONNECTED
            SyncConstraints.Net.UNMETERED -> NetworkType.UNMETERED
        }
        return Constraints.Builder().setRequiredNetworkType(
            net
        ).setRequiresBatteryNotLow(true).build()
    }

    /** Sends the waiting changes when the network allows. Called whenever something was queued. */
    fun schedulePendingOps(context: Context) {
        val request = OneTimeWorkRequestBuilder<PendingOpsWorker>()
            .setConstraints(constraints(needsServer = true))
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, BACKOFF_SECONDS, TimeUnit.SECONDS)
            .build()
        // REPLACE: a new change goes out now instead of waiting behind a run in backoff.
        // OutboxProcessor.runDue is synchronized, so a replaced run still sending is harmless.
        WorkManager.getInstance(
            context
        ).enqueueUniqueWork(PENDING_OPS, ExistingWorkPolicy.REPLACE, request)
    }

    /** Reads tags of new and changed card files (needs no network). */
    fun scheduleTagScan(context: Context) {
        val request = OneTimeWorkRequestBuilder<TagScanWorker>()
            .setConstraints(constraints(needsServer = false))
            .build()
        WorkManager.getInstance(
            context
        ).enqueueUniqueWork(TAG_SCAN, ExistingWorkPolicy.KEEP, request)
    }

    /**
     * Mirror, reconcile and send ([LibrarySync]). [userStarted] ("Sync now") runs on any network
     * and skips the power gate; background runs wait for the sync network rule.
     */
    fun scheduleLibrarySync(context: Context, userStarted: Boolean) {
        val request = OneTimeWorkRequestBuilder<LibrarySyncWorker>()
            .setConstraints(
                if (userStarted) {
                    Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()
                } else {
                    constraints(needsServer = true)
                }
            )
            .setInputData(workDataOf(KEY_USER to userStarted))
            .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, BACKOFF_SECONDS, TimeUnit.SECONDS)
            .build()
        WorkManager.getInstance(context).enqueueUniqueWork(
            LIBRARY_SYNC,
            if (userStarted) ExistingWorkPolicy.REPLACE else ExistingWorkPolicy.KEEP,
            request
        )
    }

    /** Keeps the chosen albums, playlists and starred songs downloaded (unmetered and charging). */
    fun scheduleAutoDownload(context: Context, userStarted: Boolean) {
        val constraints = if (userStarted) {
            Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()
        } else {
            // The AUTO_DOWNLOAD power rule: unmetered and charging in every profile.
            Constraints.Builder().setRequiredNetworkType(NetworkType.UNMETERED)
                .setRequiresCharging(true).setRequiresBatteryNotLow(true).build()
        }
        val request = OneTimeWorkRequestBuilder<AutoDownloadWorker>()
            .setConstraints(constraints)
            .setInputData(workDataOf(KEY_USER to userStarted))
            .build()
        WorkManager.getInstance(context).enqueueUniqueWork(
            AUTO_DOWNLOAD,
            if (userStarted) ExistingWorkPolicy.REPLACE else ExistingWorkPolicy.KEEP,
            request
        )
    }

    /** Every 6 hours: send waiting changes and read changed tags. Switched on and off by the setting. */
    fun applyPeriodic(context: Context) {
        val manager = WorkManager.getInstance(context)
        if (!SyncSettings.periodic) {
            manager.cancelUniqueWork(PERIODIC)
            return
        }
        val request = PeriodicWorkRequestBuilder<PeriodicSyncWorker>(
            SyncConstraints.PERIOD_HOURS,
            TimeUnit.HOURS
        )
            .setConstraints(constraints(needsServer = true))
            .build()
        manager.enqueueUniquePeriodicWork(PERIODIC, ExistingPeriodicWorkPolicy.UPDATE, request)
    }

    private const val BACKOFF_SECONDS = 30L
}

/** Thin wrapper: the logic is in [OutboxProcessor]. */
class PendingOpsWorker(context: Context, params: WorkerParameters) :
    CoroutineWorker(context, params),
    KoinComponent {
    private val processor: OutboxProcessor by inject()
    private val dao: OverlayDao by inject()

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        // Ratings, stars and playlist edits are user actions (always allowed); scrobbles wait
        // for their own rule.
        if (!PowerProfiles.allows(FeatureId.RATING_FLUSH)) return@withContext Result.success()
        val kinds = if (PowerProfiles.allows(FeatureId.SCROBBLE_FLUSH)) {
            null
        } else {
            OpKind.entries.toSet() - OpKind.SCROBBLE
        }
        try {
            val run = processor.runDue(onlyKinds = kinds)
            Timber.i("Pending changes: %s", run)
            // Something is left for later (network trouble): let WorkManager back off and retry.
            if (run.retried > 0) Result.retry() else Result.success()
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            // Class name only: messages of network errors can carry the server's host name.
            Timber.w("Pending changes failed: %s", e.javaClass.simpleName)
            if (dao.pendingCount() > 0) Result.retry() else Result.failure()
        }
    }
}

/** Thin wrapper around [LibrarySync]; continues itself while a mirror pass is unfinished. */
class LibrarySyncWorker(context: Context, params: WorkerParameters) :
    CoroutineWorker(context, params),
    KoinComponent {
    private val sync: LibrarySync by inject()
    private val servers: ActiveServerProvider by inject()

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        val user = inputData.getBoolean(SyncScheduler.KEY_USER, false)
        if (!user && !PowerProfiles.allows(FeatureId.RECONCILE_SYNC)) {
            Timber.i("Library sync skipped by the power profile")
            return@withContext Result.success()
        }
        if (servers.isOffline()) return@withContext Result.success()
        try {
            val run = sync.run(servers.getSelectedServerId()) { isStopped }
            Timber.i("Library sync: %s", run)
            if (run.more) {
                if (!isStopped) SyncScheduler.scheduleLibrarySync(applicationContext, user)
            } else {
                SyncScheduler.scheduleAutoDownload(applicationContext, user)
            }
            Result.success()
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            Timber.w("Library sync failed: %s", e.javaClass.simpleName)
            Result.retry()
        }
    }
}

/** Hands the [AutoDownload] plan to the existing download manager. */
class AutoDownloadWorker(context: Context, params: WorkerParameters) :
    CoroutineWorker(context, params),
    KoinComponent {
    private val planner: AutoDownload by inject()
    private val keep: KeepList by inject()
    private val ledger: SmartLedger by inject()
    private val truck: TruckStore by inject()
    private val downloads: DownloadManager by inject()
    private val servers: ActiveServerProvider by inject()
    private val factory: MusicServiceFactory by inject()

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        val user = inputData.getBoolean(SyncScheduler.KEY_USER, false)
        if (!user && !PowerProfiles.allows(FeatureId.AUTO_DOWNLOAD)) {
            Timber.i("Auto-download skipped by the power profile")
            return@withContext Result.success()
        }
        if (servers.isOffline()) return@withContext Result.success()
        val serverId = servers.getSelectedServerId()
        try {
            val starred = if (SyncSettings.keepStarred) {
                factory.forServer(serverId).musicService.getStarred2().songs
            } else {
                emptyList()
            }
            val fetched = ledger.held() +
                truck.held().filter { truck.server == serverId }.map { TrackRef(serverId, it) }
            val plan = planner.plan(serverId, starred) {
                downloads.getDownloadState(it) == DownloadState.PINNED &&
                    TrackRef(serverId, it.id) !in fetched
            }
            // What smart downloads fetched and is kept for good now is no longer theirs to delete.
            ledger.release(plan.claimed.map { TrackRef(serverId, it) })
            if (truck.server == serverId) truck.release(plan.claimed)
            // shortcut: Android 12+ refuses to start the download service from the background;
            // DownloadManager logs that and the queue runs when the app is next in front.
            if (plan.pin.isNotEmpty()) {
                downloads.downloadAsync(plan.pin, save = true, updateSaveFlag = true)
            }
            if (plan.unpin.isNotEmpty()) downloads.unpinAsync(plan.unpin)
            keep.setPinned(serverId, plan.claimed)
            Timber.i("Auto-download: %d kept, %d released", plan.pin.size, plan.unpin.size)
            Result.success()
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            Timber.w("Auto-download failed: %s", e.javaClass.simpleName)
            Result.retry()
        }
    }
}

/** Thin wrapper around [FileTagSync], one volume at a time, in slices that can be stopped. */
class TagScanWorker(context: Context, params: WorkerParameters) :
    CoroutineWorker(context, params),
    KoinComponent {
    private val sd: SdCardLibraryDao by inject()
    private val overlay: OverlayDao by inject()
    private val resolver: TrackKeyResolver by inject()

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        if (!SyncSettings.readTags || !PowerProfiles.allows(FeatureId.TAG_READS) ||
            !SdCardLibraryScanner.hasPermission(applicationContext)
        ) {
            return@withContext Result.success()
        }
        val sync = FileTagSync(sd, overlay, MediaTagReader(applicationContext), resolver)
        var more = false
        val volumes = sd.volumeNames()
        for (volume in volumes) {
            val result = SyncStatus.during(SyncJob.TAGS) {
                sync.run(volume, shouldStop = { isStopped })
            }
            Timber.i("Tag scan of %s: %s", volume, result)
            more = more || result.more
        }
        if (more && !isStopped) SyncScheduler.scheduleTagScan(applicationContext)
        Result.success()
    }
}

/** The 6-hourly run: first the waiting changes, then the tags. */
class PeriodicSyncWorker(context: Context, params: WorkerParameters) :
    CoroutineWorker(context, params),
    KoinComponent {
    private val processor: OutboxProcessor by inject()

    override suspend fun doWork(): Result = withContext(Dispatchers.IO) {
        try {
            processor.runDue()
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            Timber.w("Periodic sync failed: %s", e.javaClass.simpleName)
        }
        // The library sync and the tag scan check their own power rules when they run.
        SyncScheduler.scheduleLibrarySync(applicationContext, userStarted = false)
        if (SyncSettings.readTags && PowerProfiles.allows(FeatureId.TAG_READS)) {
            SyncScheduler.scheduleTagScan(applicationContext)
        }
        Result.success()
    }
}
