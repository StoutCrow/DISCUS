/*
 * ButtonPresses.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.os.Handler
import android.os.Looper
import android.view.KeyEvent
import androidx.annotation.OptIn
import androidx.media3.common.Player
import androidx.media3.common.util.UnstableApi
import androidx.media3.common.util.Util

/**
 * A cable has only one button: what a headset or a car adapter means is in how often it is
 * pressed. As on an iPhone, one press plays or pauses, two skip ahead and three go back.
 * Media3 knows only the first two: to it, the third press is a pause.
 */
class ButtonPresses {
    private val handler = Handler(Looper.getMainLooper())
    private var player: Player? = null
    private var count = 0

    /** Another press of the one button. It acts once no more can follow. */
    fun press(on: Player) {
        player = on
        count++
        handler.removeCallbacks(act)
        if (count == BACK) act.run() else handler.postDelayed(act, WAIT_MS)
    }

    @OptIn(UnstableApi::class)
    private val act = Runnable {
        val on = player
        val presses = count
        cancel()
        when (presses) {
            1 -> Util.handlePlayPauseButtonAction(on)
            SKIP -> on?.seekToNext()
            BACK -> on?.seekToPrevious()
        }
    }

    fun cancel() {
        handler.removeCallbacksAndMessages(null)
        player = null
        count = 0
    }

    companion object {
        private const val SKIP = 2
        private const val BACK = 3

        /** Longer than Android's 300 ms for a double tap: adapters press slower than fingers. */
        private const val WAIT_MS = 400L

        fun isOneButton(key: KeyEvent) = key.keyCode == KeyEvent.KEYCODE_HEADSETHOOK ||
            key.keyCode == KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE
    }
}
