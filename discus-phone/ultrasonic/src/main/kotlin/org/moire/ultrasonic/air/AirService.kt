/*
 * AirService.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.air

import android.content.Intent
import androidx.annotation.OptIn
import androidx.media3.common.util.UnstableApi
import androidx.media3.session.DefaultMediaNotificationProvider
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R

/**
 * Keeps radio and podcasts playing when the app is left, with a notification. It is not named to
 * other apps as a player, so that the buttons of a headset still start the music.
 */
@OptIn(UnstableApi::class)
class AirService : MediaSessionService() {
    private val air: AirPlayer by inject()

    override fun onCreate() {
        super.onCreate()
        val notifications = DefaultMediaNotificationProvider.Builder(this)
            .setNotificationId(NOTIFICATION).setChannelId(CHANNEL)
            .setChannelName(R.string.air_title).build()
        notifications.setSmallIcon(R.drawable.ic_stat_play)
        setMediaNotificationProvider(notifications)
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        air.session?.takeIf { !isSessionAdded(it) }?.let(::addSession)
        return super.onStartCommand(intent, flags, startId)
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo) = air.session

    override fun onTaskRemoved(rootIntent: Intent?) {
        if (air.now.value?.isPlaying != true) air.close()
    }

    private companion object {
        /** Not that of the music. */
        const val NOTIFICATION = 3050
        const val CHANNEL = "org.moire.ultrasonic.air"
    }
}
