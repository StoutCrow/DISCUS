/*
 * SmartDownloads.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.sync

import android.content.Context
import android.content.SharedPreferences
import android.os.StatFs
import androidx.core.content.edit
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
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.koin.core.component.KoinComponent
import org.koin.core.component.inject
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.TrackRef
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.toTrack
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.DownloadState
import org.moire.ultrasonic.service.Mixes
import org.moire.ultrasonic.util.BooleanSetting
import org.moire.ultrasonic.util.FeatureId
import org.moire.ultrasonic.util.FileUtil
import org.moire.ultrasonic.util.PowerProfiles
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.Storage
import org.moire.ultrasonic.util.StringIntSetting
import org.moire.ultrasonic.util.Util
import timber.log.Timber

private const val MB = 1024L * 1024L

/** Settings > Downloads > Smart downloads. Off until the user turns it on. */
object SmartSettings {
    const val KEY_ON = "smartDownloads"
    const val KEY_LIMIT = "smartDownloadsLimit"
    private const val DEFAULT_MB = 1000

    var on by BooleanSetting(KEY_ON, false)
    private val limitMb by StringIntSetting(KEY_LIMIT, DEFAULT_MB)
    val limitBytes: Long get() = limitMb * MB
}

/**
 * The songs that smart downloads fetched. Only these does it ever delete: a song leaves this list
 * as soon as the user downloads, pins or unpins it, and is theirs from then on.
 */
class SmartLedger(private val prefs: () -> SharedPreferences) {
    fun held(): Set<TrackRef> = read(HELD)

    /** Songs the user deleted; they are not fetched again. */
    fun refused(): Set<TrackRef> = read(REFUSED)

    @Synchronized
    fun add(song: TrackRef) = write(HELD, held() + song)

    @Synchronized
    fun release(songs: Collection<TrackRef>) {
        val held = held()
        if (songs.any { it in held }) write(HELD, held - songs.toSet())
    }

    /** The user deleted [songs]. Only what was fetched here has to be remembered. */
    @Synchronized
    fun refuse(songs: Collection<TrackRef>) {
        val mine = songs.filter { it in held() }
        if (mine.isEmpty()) return
        write(REFUSED, refused() + mine)
        release(mine)
    }

    private fun read(key: String): Set<TrackRef> =
        prefs().getStringSet(key, null).orEmpty().mapNotNullTo(LinkedHashSet()) {
            val server = it.substringBefore(':').toIntOrNull() ?: return@mapNotNullTo null
            TrackRef(server, it.substringAfter(':'))
        }

    private fun write(key: String, songs: Set<TrackRef>) = prefs().edit {
        putStringSet(key, songs.mapTo(HashSet()) { "${it.sourceServerId}:${it.remoteTrackId}" })
    }

    private companion object {
        const val HELD = "smartDownloadsHeld"
        const val REFUSED = "smartDownloadsRefused"
    }
}

/** What to fetch and which of the held songs to delete for it. */
data class SmartPlan(val fetch: List<Track>, val drop: Set<String>)

object SmartPlanner {
    /**
     * Fills [budget] bytes with the songs [worth] keeping, the best first. [held] are the sizes of
     * the songs already fetched. Of those, one is dropped only if it is in [listed], so that a
     * list the server cut short deletes nothing.
     */
    fun plan(
        worth: List<Track>,
        listed: Set<String>,
        held: Map<String, Long>,
        budget: Long,
        estimate: (Track) -> Long
    ): SmartPlan {
        var used = held.filterKeys { it !in listed }.values.sum()
        val chosen = worth.filter {
            val size = held[it.id] ?: estimate(it)
            (used + size <= budget).also { fits -> if (fits) used += size }
        }
        val ids = chosen.mapTo(HashSet()) { it.id }
        return SmartPlan(
            fetch = chosen.filter { it.id !in held },
            drop = held.keys.filterTo(HashSet()) { it in listed && it !in ids }
        )
    }

    /** What a song will take: its size on the server, or less when it is converted on the way. */
    fun estimate(track: Track, maxKbps: Int): Long {
        val seconds = track.duration ?: DEFAULT_SECONDS
        val converted = if (maxKbps > 0) seconds * maxKbps * BYTES_PER_KBIT else Long.MAX_VALUE
        val whole = track.size?.takeIf { it > 0 } ?: (seconds * DEFAULT_KBPS * BYTES_PER_KBIT)
        return minOf(whole, converted)
    }

    private const val BYTES_PER_KBIT = 125L
    private const val DEFAULT_KBPS = 320
    private const val DEFAULT_SECONDS = 240
}

/** Keeps the songs the user likes and plays most on the phone, within a limit. */
class SmartDownloads(
    private val ledger: SmartLedger,
    private val mixes: Mixes,
    private val downloads: DownloadManager,
    private val servers: ActiveServerProvider,
    private val copies: PhoneCopies,
    private val free: () -> Long = ::freeOnPhone
) {
    data class Held(val songs: Int, val bytes: Long)

    /** One at a time: a second run would take the song that is just being fetched for a lost one. */
    private val running = Mutex()

    /** Reads the disk: call it off the main thread. */
    fun held(): Held = sizes().let { Held(it.size, it.values.sum()) }

    /** The user downloads, pins or unpins [tracks]: from now on they are theirs. */
    fun onKeptByHand(tracks: List<Track>) = ledger.release(tracks.map(::refOf))

    fun onDeletedByHand(tracks: List<Track>) = ledger.refuse(tracks.map(::refOf))

    /** Deletes everything it fetched, and nothing else. */
    suspend fun removeAll() = withContext(Dispatchers.IO) {
        running.withLock { sizes().keys.forEach { drop(it) } }
    }

    /** They stay on the phone as if downloaded by hand. */
    fun giveAll() = ledger.release(ledger.held())

    /** True when it stopped before everything was here. */
    suspend fun run(deadline: Long): Boolean = withContext(Dispatchers.IO) {
        running.withLock {
            SmartSettings.on && !servers.isOffline() &&
                fill(servers.getSelectedServerId(), deadline)
        }
    }

    private suspend fun fill(serverId: Int, deadline: Long): Boolean {
        val held = sizes()
        // What is gone or was unpinned meanwhile is no longer held.
        ledger.release(ledger.held() - held.keys)
        val here = held.filterKeys { it.sourceServerId == serverId }
            .mapKeys { it.key.remoteTrackId }
        val (songs, worth) = mixes.worthKeeping { it.id in here }
        val refused = ledger.refused()
        val maxKbps = Settings.maxBitRatePinning
        val total = held.values.sum()
        val plan = SmartPlanner.plan(
            worth = worth.filter {
                it.id in here || (TrackRef(serverId, it.id) !in refused && !isOnPhone(it))
            },
            listed = songs.mapTo(HashSet()) { it.id },
            held = here,
            budget = minOf(SmartSettings.limitBytes, total + free() - RESERVE) -
                (total - here.values.sum()),
            estimate = { SmartPlanner.estimate(it, maxKbps) }
        )
        Timber.i("Smart downloads: %d to fetch, %d to drop", plan.fetch.size, plan.drop.size)
        plan.drop.forEach { drop(TrackRef(serverId, it)) }
        return plan.fetch.any { !fetch(it, serverId, deadline) }
    }

    /** False when it is time to stop. */
    private suspend fun fetch(track: Track, serverId: Int, deadline: Long): Boolean {
        val goesOn = SmartSettings.on && !Util.isNetworkRestricted() &&
            servers.getSelectedServerId() == serverId
        if (!goesOn || System.currentTimeMillis() > deadline) return false
        val song = TrackRef(serverId, track.id)
        // Before it is fetched: were the app killed in between, nobody would know whose it is.
        ledger.add(song)
        val state = downloads.fetchNow(track, serverId)
        if (state != DownloadState.PINNED) ledger.release(listOf(song))
        return state == DownloadState.PINNED
    }

    private suspend fun drop(song: TrackRef) {
        val entry = catalog().get(song.sourceServerId, song.remoteTrackId) ?: return
        ledger.release(listOf(song))
        downloads.deleteAsync(listOf(entry.toTrack(entry.localPath)))
    }

    /** The size of each song it holds that is really here. */
    private fun sizes(): Map<TrackRef, Long> {
        val sizes = LinkedHashMap<TrackRef, Long>()
        ledger.held().forEach { song ->
            catalog().get(song.sourceServerId, song.remoteTrackId)
                ?.takeIf { it.pinned && Storage.isPathExists(it.localPath) }
                ?.let { sizes[song] = Storage.getFromPath(it.localPath)?.length ?: 0 }
        }
        return sizes
    }

    private fun isOnPhone(track: Track) = isSdTrackId(track.id) ||
        downloads.getDownloadState(track) != DownloadState.IDLE ||
        copies.copy(PhoneCopies.keyOf(track)) != null

    private fun catalog() = servers.offlineMetaDatabase.localMediaCatalogDao()

    private fun refOf(track: Track) = TrackRef(
        if (track.serverId > 0) track.serverId else servers.getSelectedServerId(),
        track.id
    )

    private companion object {
        /** Room that is left on the phone for everything else. */
        const val RESERVE = 1024 * MB

        // A folder picked in Android's own picker has no path to ask; its card is not checked.
        fun freeOnPhone(): Long = runCatching {
            StatFs(FileUtil.musicDirectory.path).availableBytes
        }.getOrDefault(SmartSettings.limitBytes + RESERVE)
    }
}

object SmartSchedule {
    private const val DAILY = "discus.smartDownloads"
    private const val NOW = "discus.smartDownloadsNow"
    const val KEY_USER = "userStarted"
    private const val BACKOFF_SECONDS = 30L

    private fun constraints(charging: Boolean) = Constraints.Builder()
        .setRequiredNetworkType(NetworkType.UNMETERED)
        .setRequiresCharging(charging)
        .setRequiresBatteryNotLow(true)
        .setRequiresStorageNotLow(true)
        .build()

    /** Once a day, on Wi-Fi while charging; or not at all when it is off. */
    fun apply(context: Context) {
        val manager = WorkManager.getInstance(context)
        if (!SmartSettings.on) {
            manager.cancelUniqueWork(DAILY)
            manager.cancelUniqueWork(NOW)
            return
        }
        val daily = PeriodicWorkRequestBuilder<SmartDownloadWorker>(1, TimeUnit.DAYS)
            .setConstraints(constraints(charging = true))
            .setInitialDelay(1, TimeUnit.DAYS)
            .setBackoffCriteria(BackoffPolicy.LINEAR, BACKOFF_SECONDS, TimeUnit.SECONDS)
            .build()
        manager.enqueueUniquePeriodicWork(DAILY, ExistingPeriodicWorkPolicy.UPDATE, daily)
        // The user just changed something here: do it now, though only on Wi-Fi.
        val now = OneTimeWorkRequestBuilder<SmartDownloadWorker>()
            .setConstraints(constraints(charging = false))
            .setInputData(workDataOf(KEY_USER to true))
            .setBackoffCriteria(BackoffPolicy.LINEAR, BACKOFF_SECONDS, TimeUnit.SECONDS)
            .build()
        manager.enqueueUniqueWork(NOW, ExistingWorkPolicy.REPLACE, now)
    }
}

/** Thin wrapper around [SmartDownloads]; Android ends it when the Wi-Fi goes. */
class SmartDownloadWorker(context: Context, params: WorkerParameters) :
    CoroutineWorker(context, params),
    KoinComponent {
    private val smart: SmartDownloads by inject()

    override suspend fun doWork(): Result {
        val user = inputData.getBoolean(SmartSchedule.KEY_USER, false)
        if (!user && !PowerProfiles.allows(FeatureId.AUTO_DOWNLOAD)) return Result.success()
        return try {
            val more = smart.run(System.currentTimeMillis() + TimeUnit.MINUTES.toMillis(MINUTES))
            if (more && runAttemptCount < MAX_ATTEMPTS) Result.retry() else Result.success()
        } catch (e: CancellationException) {
            throw e
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            // Class name only: messages of network errors can carry the server's host name.
            Timber.w("Smart downloads failed: %s", e.javaClass.simpleName)
            Result.success()
        }
    }

    private companion object {
        /** Android stops a worker after ten. */
        const val MINUTES = 8L
        const val MAX_ATTEMPTS = 20
    }
}
