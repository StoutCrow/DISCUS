/*
 * PageColour.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.graphics.Bitmap
import android.graphics.Color
import androidx.core.graphics.ColorUtils
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import com.google.common.util.concurrent.ListenableFuture
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.FileUtil
import org.moire.ultrasonic.util.ThemeSettings
import org.moire.ultrasonic.view.PageBackdrop
import timber.log.Timber

/** Colours the top of [fragment]'s page from a cover, while its view lives. */
class PageColour(
    private val fragment: Fragment,
    private val imageLoaderProvider: ImageLoaderProvider,
    private val onColour: (Int) -> Unit = {}
) {
    val backdrop: PageBackdrop? = fragment.requireActivity().findViewById(R.id.page_backdrop)
    private var job: Job? = null

    fun follow(entry: MusicDirectory.Child) = read {
        val loader = imageLoaderProvider.getImageLoader()
        if (entry is Track) {
            loader.getImage(entry, false, CoverColor.READ_PX)
        } else {
            val key = withContext(Dispatchers.IO) { FileUtil.getAlbumArtKey(entry, false) }
            loader.getImage(entry.coverArt, key, false, 0)
        }
    }

    fun followArtist(coverArt: String, name: String?) = read {
        imageLoaderProvider.getImageLoader()
            .getImage(coverArt, FileUtil.getArtistArtKey(name, false), false, 0)
    }

    @Suppress("TooGenericExceptionCaught") // a cover that can't be read leaves the page plain
    private fun read(load: suspend () -> ListenableFuture<Bitmap>) {
        if (backdrop == null || !ThemeSettings.coverColours) return
        job?.cancel()
        job = fragment.viewLifecycleOwner.lifecycleScope.launch {
            val colour = try {
                val image = load().await()
                val main = withContext(Dispatchers.Default) { CoverColor.dominant(image) }
                onColour(main)
                ColorUtils.setAlphaComponent(main, STRENGTH)
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (e: Exception) {
                Timber.i(e, "No cover colour for the page")
                Color.TRANSPARENT
            }
            backdrop.fadeTo(colour)
        }
    }

    private companion object {
        const val STRENGTH = 0x70
    }
}
