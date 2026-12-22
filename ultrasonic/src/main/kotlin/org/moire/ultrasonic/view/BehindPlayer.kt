/*
 * BehindPlayer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.graphics.Bitmap
import android.graphics.Rect
import android.os.Handler
import android.os.Looper
import android.view.PixelCopy
import android.view.View
import android.view.Window
import timber.log.Timber

/**
 * A picture of the screen the player was opened from. The player replaces that screen, so this
 * is what shows behind it while it is pulled down.
 */
object BehindPlayer {
    private const val MAX_WIDTH = 720

    var picture: Bitmap? = null
        private set

    /** To be called before the player shows: what is on the screen now is copied. */
    fun take(window: Window, content: View) {
        picture = null
        if (!content.isLaidOut || content.width == 0 || content.height == 0) return
        val place = IntArray(2).also(content::getLocationInWindow)
        val area = Rect(0, 0, content.width, content.height).apply { offset(place[0], place[1]) }
        val width = minOf(content.width, MAX_WIDTH)
        val copy = Bitmap.createBitmap(
            width,
            content.height * width / content.width,
            Bitmap.Config.ARGB_8888
        )
        try {
            PixelCopy.request(window, area, copy, { result ->
                if (result == PixelCopy.SUCCESS) picture = copy
            }, Handler(Looper.getMainLooper()))
        } catch (error: IllegalArgumentException) {
            // Nothing was drawn yet, such as when the app opens at the player.
            Timber.d(error, "No picture of the screen behind the player")
        }
    }
}
