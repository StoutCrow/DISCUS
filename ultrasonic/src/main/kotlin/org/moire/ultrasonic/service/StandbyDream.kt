/*
 * StandbyDream.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.service.dreams.DreamService
import android.view.ContextThemeWrapper
import android.view.LayoutInflater
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.view.StandbyScreen

/**
 * The standby screen as Android's screen saver: Android itself shows it while the phone charges
 * or stands in a dock, and any touch ends it. The user picks it in Android's settings.
 */
class StandbyDream : DreamService() {
    private val playback: PlaybackRepository by inject()
    private val images: ImageLoaderProvider by inject()
    private val lyrics: LyricsLoader by inject()
    private var scope: CoroutineScope? = null

    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        isInteractive = false
        isFullscreen = true
        val themed = ContextThemeWrapper(this, R.style.UltrasonicTheme_Black)
        val view = LayoutInflater.from(themed).inflate(R.layout.car_standby, null)
        view.setBackgroundColor(getColor(android.R.color.black))
        setContentView(view)
        val screen = StandbyScreen(view, playback, images, lyrics)
        screen.show(true)
        scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate).also {
            it.launch { screen.follow() }
        }
    }

    override fun onDetachedFromWindow() {
        scope?.cancel()
        scope = null
        super.onDetachedFromWindow()
    }
}
