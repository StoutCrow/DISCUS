/*
 * TruckWork.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.truck

import android.content.Context
import android.os.StatFs
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CancellationException
import org.koin.core.component.KoinComponent
import org.koin.core.component.inject
import org.moire.ultrasonic.api.subsonic.SubsonicError
import org.moire.ultrasonic.api.subsonic.SubsonicRESTException
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.toTrack
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.DownloadState
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.sync.SmartPlanner
import org.moire.ultrasonic.util.BooleanSetting
import org.moire.ultrasonic.util.FileUtil
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.Storage
import org.moire.ultrasonic.util.Util
import timber.log.Timber

/** Settings > Downloads > Truck list. On from the start: nothing comes without a pick on a PC. */
object TruckSettings {
    const val KEY_ON = "truckList"
    var on by BooleanSetting(KEY_ON, true)
}

class MusicTruckServer(private val services: MusicServiceFactory) : TruckServer {
    override suspend fun songs(pick: TruckPick, server: Int): TruckServer.Answer = try {
        val service = services.forServer(server).musicService
        val songs = if (pick.kind == TruckPick.ALBUM) {
            service.getAlbumAsDir(pick.id, pick.name, refresh = true)
        } else {
            service.getPlaylist(pick.id, pick.name)
        }
        val tracks = songs.getTracks().filter { !it.isVideo }
        val name = if (pick.kind == TruckPick.ALBUM) tracks.firstOrNull()?.album else songs.name
        TruckServer.Answer.Songs(name?.takeIf { it.isNotBlank() }, tracks)
    } catch (e: SubsonicRESTException) {
        answerTo(e.error)
    } catch (@Suppress("SwallowedException") e: IllegalArgumentException) {
        // The server was taken out of the app.
        TruckServer.Answer.Refused
    } catch (e: CancellationException) {
        throw e
    } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
        // Class name only: messages of network errors can carry the server's host name.
        Timber.w("The truck list got no answer: %s", e.javaClass.simpleName)
        TruckServer.Answer.None
    }

    private fun answerTo(error: SubsonicError) = when (error) {
        SubsonicError.RequestedDataWasNotFound -> TruckServer.Answer.Missing

        SubsonicError.WrongUsernameOrPassword,
        SubsonicError.TokenAuthNotSupportedForLDAP,
        SubsonicError.UserNotAuthorizedForOperation -> TruckServer.Answer.Refused

        else -> TruckServer.Answer.None
    }
}

class DiscusTruckPhone(
    private val servers: ActiveServerProvider,
    private val downloads: DownloadManager,
    private val copies: PhoneCopies,
    private val playback: () -> PlaybackRepository
) : TruckPhone {
    private fun entry(song: String, server: Int) =
        servers.offlineMetaDatabase.localMediaCatalogDao().get(server, song)

    override fun size(song: String, server: Int): Long? = entry(song, server)
        ?.takeIf { Storage.isPathExists(it.localPath) }
        ?.let { Storage.getFromPath(it.localPath)?.length }

    override fun has(track: Track): Boolean {
        val state = downloads.getDownloadState(track)
        return state == DownloadState.DONE || state == DownloadState.PINNED ||
            copies.copy(PhoneCopies.keyOf(track)) != null
    }

    override fun estimate(track: Track): Long =
        SmartPlanner.estimate(track, Settings.maxBitRatePinning)

    // A folder picked in Android's own picker has no path to ask; its card is not checked.
    override fun free(): Long = runCatching {
        StatFs(FileUtil.musicDirectory.path).availableBytes
    }.getOrDefault(Long.MAX_VALUE / 2)

    override fun isOnWifi(): Boolean = Util.hasNetwork() && !Util.isNetworkRestricted()

    override fun playing(): String? = playback().snapshot.value.currentMediaItem?.mediaId

    override suspend fun fetch(track: Track, server: Int) = downloads.fetchNow(track, server)

    override suspend fun drop(song: String, server: Int) {
        val entry = entry(song, server) ?: return
        downloads.deleteAsync(listOf(entry.toTrack(entry.localPath)))
    }
}

/** When the truck list is looked at: as the app opens, once a day, and when there is Wi-Fi. */
object TruckSchedule {
    private const val NOW = "discus.truckNow"
    private const val WIFI = "discus.truckWifi"
    private const val DAILY = "discus.truckDaily"

    fun onOpen(context: Context) {
        if (HistorySharing.folder.isEmpty() || !TruckSettings.on) return
        checkNow(context)
        val daily = PeriodicWorkRequestBuilder<TruckWorker>(1, TimeUnit.DAYS)
            .setConstraints(onWifi())
            .setInitialDelay(1, TimeUnit.DAYS)
            .build()
        WorkManager.getInstance(context)
            .enqueueUniquePeriodicWork(DAILY, ExistingPeriodicWorkPolicy.KEEP, daily)
    }

    fun checkNow(context: Context) {
        WorkManager.getInstance(context).enqueueUniqueWork(
            NOW,
            ExistingWorkPolicy.KEEP,
            OneTimeWorkRequestBuilder<TruckWorker>().build()
        )
    }

    /** After the running one, if there is one. */
    fun goOnWithWifi(context: Context) {
        WorkManager.getInstance(context).enqueueUniqueWork(
            WIFI,
            ExistingWorkPolicy.APPEND_OR_REPLACE,
            OneTimeWorkRequestBuilder<TruckWorker>().setConstraints(onWifi()).build()
        )
    }

    fun stop(context: Context) = WorkManager.getInstance(context).run {
        listOf(NOW, WIFI, DAILY).forEach(::cancelUniqueWork)
    }

    private fun onWifi() = Constraints.Builder()
        .setRequiredNetworkType(NetworkType.UNMETERED)
        .setRequiresBatteryNotLow(true)
        .build()
}

/** Thin wrapper around [TruckList]. */
class TruckWorker(context: Context, params: WorkerParameters) :
    CoroutineWorker(context, params),
    KoinComponent {
    private val truck: TruckList by inject()
    private val servers: ActiveServerProvider by inject()

    override suspend fun doWork(): Result {
        val server = if (servers.isOffline()) 0 else servers.getSelectedServerId()
        val state = try {
            truck.check(server, System.currentTimeMillis() + TimeUnit.MINUTES.toMillis(MINUTES))
        } catch (e: IOException) {
            Timber.w("The truck list failed: %s", e.javaClass.simpleName)
            null
        }
        Timber.i("Truck list: %s", state)
        val goesOn = state == TruckList.State.DOWNLOADING || state == TruckList.State.WAITING
        if (goesOn) TruckSchedule.goOnWithWifi(applicationContext)
        return Result.success()
    }

    private companion object {
        /** Android stops a worker after ten. */
        const val MINUTES = 8L
    }
}
