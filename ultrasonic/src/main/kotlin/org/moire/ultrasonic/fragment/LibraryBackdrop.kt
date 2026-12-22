/*
 * LibraryBackdrop.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.animation.ArgbEvaluator
import android.animation.ValueAnimator
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.view.View
import androidx.core.graphics.ColorUtils
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.FileUtil
import timber.log.Timber

/** The colour at the top of the Library home, taken from the large cover in front. */
class LibraryBackdrop(
    private val view: View,
    private val scope: CoroutineScope,
    private val imageLoaderProvider: ImageLoaderProvider
) {
    private val gradient = GradientDrawable().apply {
        orientation = GradientDrawable.Orientation.TOP_BOTTOM
    }
    private var shown = Color.TRANSPARENT
    private var job: Job? = null
    private var animator: ValueAnimator? = null

    init {
        view.background = gradient
        paint(shown)
    }

    @Suppress("TooGenericExceptionCaught") // a cover that can't be read leaves the page plain
    fun follow(album: Album) {
        job?.cancel()
        job = scope.launch {
            val colour = try {
                val cover = imageLoaderProvider.getImageLoader()
                    .getImage(album.coverArt, FileUtil.getAlbumArtKey(album, false), false, 0)
                ColorUtils.setAlphaComponent(CoverColor.dominant(cover.await()), STRENGTH)
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (e: Exception) {
                Timber.i(e, "No cover colour for the Library")
                Color.TRANSPARENT
            }
            fadeTo(colour)
        }
    }

    fun stop() {
        job?.cancel()
        animator?.cancel()
    }

    // With Android's animations off, the animator jumps to its end by itself.
    private fun fadeTo(colour: Int) {
        animator?.cancel()
        animator = ValueAnimator.ofObject(ArgbEvaluator(), shown, colour).apply {
            duration = FADE_MS
            addUpdateListener { paint(it.animatedValue as Int) }
            start()
        }
    }

    private fun paint(colour: Int) {
        shown = colour
        gradient.colors = intArrayOf(colour, ColorUtils.setAlphaComponent(colour, 0))
    }

    private companion object {
        const val STRENGTH = 0x60
        const val FADE_MS = 250L
    }
}
