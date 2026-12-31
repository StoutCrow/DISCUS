/*
 * RoomService.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.annotation.SuppressLint
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.net.wifi.WifiManager
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.RoomActivity
import org.moire.ultrasonic.link.RoomGuest
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.NotificationUtil
import org.moire.ultrasonic.util.SongText
import timber.log.Timber

/** Keeps this phone in a room while the screen is off or another app is open. */
class RoomService :
    Service(),
    CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.Main) {
    private val room: RoomGuest by inject()
    private var watching: Job? = null
    private val wifi by lazy {
        val mode = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            WifiManager.WIFI_MODE_FULL_LOW_LATENCY
        } else {
            @Suppress("DEPRECATION")
            WifiManager.WIFI_MODE_FULL_HIGH_PERF
        }
        applicationContext.getSystemService(WifiManager::class.java)
            .createWifiLock(mode, "discus:room").apply { setReferenceCounted(false) }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        NotificationUtil.ensureNotificationChannel(
            CHANNEL,
            getString(R.string.room_channel),
            NotificationManagerCompat.IMPORTANCE_LOW,
            NotificationManagerCompat.from(this)
        )
        startForeground(NOTIFICATION, notification(room.view.value))
        if (intent?.action == LEAVE) room.leave()
        if (watching == null) {
            wifi.acquire()
            watching = launch { room.view.collect(::show) }
        }
        return START_NOT_STICKY
    }

    @SuppressLint("MissingPermission") // One of a running service: without it nothing is shown.
    private fun show(view: RoomGuest.View?) {
        if (view == null) return stopSelf()
        NotificationManagerCompat.from(this).notify(NOTIFICATION, notification(view))
    }

    private fun notification(view: RoomGuest.View?) = NotificationCompat.Builder(this, CHANNEL)
        .setSmallIcon(R.drawable.ic_stat_play)
        .setContentTitle(view?.play?.song?.title ?: getString(R.string.room_title))
        .setContentText(
            SongText.line(
                SongText.artists(view?.play?.song?.artist),
                view?.pc?.ifEmpty { null }?.let { getString(R.string.room_with, it) }
            )
        )
        .setContentIntent(
            PendingIntent.getActivity(
                this,
                0,
                Intent(this, RoomActivity::class.java),
                PendingIntent.FLAG_IMMUTABLE
            )
        )
        .addAction(
            0,
            getString(R.string.room_leave),
            PendingIntent.getService(
                this,
                0,
                Intent(this, RoomService::class.java).setAction(LEAVE),
                PendingIntent.FLAG_IMMUTABLE
            )
        )
        .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
        .setOnlyAlertOnce(true)
        .setOngoing(true)
        .build()

    override fun onDestroy() {
        wifi.release()
        cancel()
        super.onDestroy()
    }

    companion object {
        private const val CHANNEL = "org.moire.ultrasonic.room"
        private const val NOTIFICATION = 3040
        private const val LEAVE = "leave"

        /** False when Android doesn't let the app start one now. */
        fun open(context: Context): Boolean = try {
            ContextCompat.startForegroundService(context, Intent(context, RoomService::class.java))
            true
        } catch (e: IllegalStateException) {
            Timber.i(e, "Not allowed to join a room now")
            false
        }
    }
}
