/*
 * SpineMaker.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.graphics.Bitmap
import android.util.LruCache
import java.io.IOException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.view.ShelfPicture

/** Makes the spines on the shelf, away from the main thread, and keeps the last ones. */
class SpineMaker(private val covers: ImageLoaderProvider, private val scope: CoroutineScope) {
    private val made = LruCache<String, Bitmap>(KEPT)
    private val worker = Dispatchers.Default.limitedParallelism(1)

    fun show(view: ShelfPicture, thing: DiscItem, text: String) {
        (view.getTag(R.id.cover_load_job) as? Job)?.cancel()
        val key = listOf(thing.case, thing.isOwned, thing.album?.coverArt, text).joinToString("|")
        val there = made[key]
        view.showEdge(thing.case, there)
        if (there != null) return
        val job = scope.launch {
            // Not for one that only flies past.
            delay(REST_MS)
            val density = view.resources.displayMetrics.density
            val (cover, isFinal) = coverOf(thing, (SIZE_DP * density).toInt())
            val picture = withContext(worker) {
                ShelfPicture.edgeOf(thing.case, text, thing.isOwned, cover, density)
            }
            if (isFinal) made.put(key, picture)
            view.showEdge(thing.case, picture)
        }
        view.setTag(R.id.cover_load_job, job)
    }

    /** Without one, and to be tried again, when it can not be loaded now. */
    private suspend fun coverOf(thing: DiscItem, size: Int): Pair<Bitmap?, Boolean> {
        val album = thing.album?.takeIf { it.coverArt != null } ?: return null to true
        return try {
            covers.getImageLoader().getImage(album, false, size).await() to true
        } catch (@Suppress("SwallowedException") e: IOException) {
            null to false
        }
    }

    private companion object {
        const val KEPT = 400
        const val REST_MS = 60L

        /** Only the colors of the cover are seen. */
        const val SIZE_DP = 32
    }
}
