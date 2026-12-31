/*
 * TvSpeakerService.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.app.Notification
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.wifi.WifiManager
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import org.koin.core.component.KoinComponent
import org.koin.core.component.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.link.DeviceLink
import org.moire.ultrasonic.link.HomeNetwork
import org.moire.ultrasonic.link.PairedDevices
import org.moire.ultrasonic.link.RemoteSpeaker
import org.moire.ultrasonic.link.RoomFollower
import org.moire.ultrasonic.util.NotificationUtil
import org.moire.ultrasonic.util.NotificationUtil.stopForegroundRemoveNotification
import timber.log.Timber

/**
 * Keeps [DeviceLink] connected in the background on Android TV so the TV stays reachable as a
 * paired speaker even when [TvActivity] is not in the foreground or nothing is playing.
 */
class TvSpeakerService :
    Service(),
    KoinComponent {
    private val deviceLink: DeviceLink by inject()
    private val paired: PairedDevices by inject()
    private val room: RoomFollower by inject()
    private val remote: RemoteSpeaker by inject()

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var wifiLock: WifiManager.WifiLock? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        UApp.instance?.takeIf { !it.initiated }?.startKoin()
        super.onCreate()
        Timber.i("TvSpeakerService created")

        val notification = buildNotification()
        val type = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK
        } else {
            0
        }
        ServiceCompat.startForeground(this, NOTIFICATION_ID, notification, type)

        acquireWifiLock()
        attachAndStart()

        scope.launch {
            paired.all.collect { devices ->
                if (devices.isEmpty()) {
                    Timber.i("No paired devices left, stopping TvSpeakerService")
                    stopSelf()
                }
            }
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        attachAndStart()
        return START_STICKY
    }

    override fun onDestroy() {
        Timber.i("TvSpeakerService destroyed")
        scope.cancel()
        releaseWifiLock()
        stopForegroundRemoveNotification()
        super.onDestroy()
    }

    private fun attachAndStart() {
        deviceLink.room = room
        deviceLink.remote = remote
        if (HomeNetwork.allowed && paired.all.value.isNotEmpty()) {
            deviceLink.start()
        }
    }

    @Suppress("DEPRECATION")
    private fun acquireWifiLock() {
        val wifi = applicationContext.getSystemService(WifiManager::class.java) ?: return
        val mode = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            WifiManager.WIFI_MODE_FULL_LOW_LATENCY
        } else {
            WifiManager.WIFI_MODE_FULL_HIGH_PERF
        }
        wifiLock = wifi.createWifiLock(mode, WIFI_LOCK_TAG).apply {
            setReferenceCounted(false)
            acquire()
        }
    }

    private fun releaseWifiLock() {
        runCatching {
            wifiLock?.takeIf { it.isHeld }?.release()
        }
        wifiLock = null
    }

    private fun buildNotification(): Notification {
        val manager = NotificationManagerCompat.from(this)
        NotificationUtil.ensureNotificationChannel(
            id = CHANNEL_ID,
            name = CHANNEL_NAME,
            importance = NotificationManagerCompat.IMPORTANCE_LOW,
            notificationManager = manager
        )
        val openTv = PendingIntent.getActivity(
            this,
            0,
            Intent(this, TvActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.media3_notification_small_icon)
            .setContentTitle(getString(R.string.common_appname))
            .setContentText(NOTIFICATION_TEXT)
            .setContentIntent(openTv)
            .setOngoing(true)
            .setSilent(true)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .build()
    }

    companion object {
        private const val CHANNEL_ID = "org.moire.ultrasonic.tv_speaker"
        private const val CHANNEL_NAME = "TV speaker connection"
        private const val NOTIFICATION_TEXT = "Ready for remote playback"
        private const val NOTIFICATION_ID = 3011
        private const val WIFI_LOCK_TAG = "Discus:TvSpeaker"

        fun start(context: Context) {
            val intent = Intent(context, TvSpeakerService::class.java)
            ContextCompat.startForegroundService(context, intent)
        }

        fun stop(context: Context) {
            context.stopService(Intent(context, TvSpeakerService::class.java))
        }
    }
}
