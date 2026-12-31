/*
 * ImageLoader.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.imageloader

import android.content.Context
import android.graphics.Bitmap
import android.view.View
import android.widget.ImageView
import coil3.SingletonImageLoader
import coil3.dispose
import coil3.load
import coil3.request.crossfade
import coil3.request.error
import coil3.request.placeholder
import coil3.toBitmap
import coil3.transition.CrossfadeDrawable
import com.google.common.util.concurrent.ListenableFuture
import java.io.File
import java.io.IOException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.guava.future
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.SubsonicAPIClient
import org.moire.ultrasonic.api.subsonic.throwOnFailure
import org.moire.ultrasonic.api.subsonic.toStreamResponse
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.isSdCoverId
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.sdCoverPath
import org.moire.ultrasonic.domain.Artist
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.FileUtil
import org.moire.ultrasonic.util.PowerProfiles
import org.moire.ultrasonic.util.SdCoverArt
import timber.log.Timber

/**
 * Our new image loader which uses coil as a backend.
 */
class ImageLoader(
    private val context: Context,
    apiClient: SubsonicAPIClient,
    private val config: ImageLoaderConfig
) : CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.Main) {
    // Shortcut
    @Suppress("VariableNaming", "PropertyName")
    val API = apiClient.api

    private fun load(request: ImageRequest) = when (request) {
        is ImageRequest.CoverArt -> loadCoverArt(request)
        is ImageRequest.Avatar -> loadAvatar(request)
    }

    private fun loadCoverArt(request: ImageRequest.CoverArt) {
        val profile = PowerProfiles.ui()
        request.imageView?.load(
            CoverArtRequest(
                request.entityId,
                request.cacheKey,
                request.size,
                minOf(profile.maxCoverPx, request.decodeCap),
                // Drawn in an ImageView and never read back: keep the pixels on the GPU only.
                hardware = true,
                phoneKey = request.phoneKey
            )
        ) {
            crossfade(profile.animations)
            request.onResult?.let { report ->
                listener(
                    onSuccess = { _, _ -> report(true) },
                    onError = { _, _ -> report(false) }
                )
            }
            val small = request.size != config.largeSize
            val context = request.imageView.context
            val old = request.imageView.drawable?.takeIf { request.keepOld }
            if (old != null) {
                // Not the fade itself: they would pile up inside each other.
                placeholder((old as? CrossfadeDrawable)?.end ?: old)
            } else if (request.placeHolderDrawableRes != null) {
                val drawn = request.placeHolderDrawableRes.takeIf { small }
                    ?.let { Placeholders.small(context, it) }
                if (drawn == null) {
                    placeholder(request.placeHolderDrawableRes)
                } else {
                    placeholder(drawn)
                }
            }
            if (request.errorDrawableRes != null) {
                val drawn = request.errorDrawableRes.takeIf { small }
                    ?.let { Placeholders.small(context, it) }
                if (drawn == null) error(request.errorDrawableRes) else error(drawn)
            }
        }
    }

    private fun getCoverArt(request: CoverArtRequest): ListenableFuture<Bitmap> {
        val imageRequest = coil3.request.ImageRequest.Builder(context).data(request).build()
        return future {
            val image =
                SingletonImageLoader.get(context).execute(imageRequest).image ?: throw IOException()
            image.toBitmap()
        }
    }

    private fun loadAvatar(request: ImageRequest.Avatar) {
        request.imageView?.load(AvatarRequest(request.username)) {
            if (request.placeHolderDrawableRes != null) {
                placeholder(request.placeHolderDrawableRes)
            }
            if (request.errorDrawableRes != null) {
                error(request.errorDrawableRes)
            }
        }
    }

    /** The cover of [entry] as a Bitmap no larger than about [decodeCap]. */
    fun getImage(
        entry: MusicDirectory.Child,
        large: Boolean,
        decodeCap: Int
    ): ListenableFuture<Bitmap> = future {
        val key = withContext(Dispatchers.IO) { FileUtil.getAlbumArtKey(entry, large) }
        val id = entry.coverArt ?: throw IOException("No cover")
        val request = CoverArtRequest(
            id,
            key!!,
            resolveSize(0, large),
            decodeCap,
            phoneKey = phoneKeyOf(entry)
        )
        getCoverArt(request).await()
    }

    private fun phoneKeyOf(entry: MusicDirectory.Child?): String? =
        (entry as? Track)?.takeUnless { isSdTrackId(it.id) }?.let(PhoneCopies::keyOf)

    /**
     * Load the cover of a given entry into a Bitmap
     */
    fun getImage(
        id: String?,
        cacheKey: String?,
        large: Boolean,
        size: Int
    ): ListenableFuture<Bitmap> {
        val requestedSize = resolveSize(size, large)
        val request = CoverArtRequest(id!!, cacheKey!!, requestedSize)
        return getCoverArt(request)
    }

    /**
     * Load the cover of a given entry into an ImageView
     */
    @JvmOverloads
    fun loadImage(
        view: View?,
        entry: MusicDirectory.Child?,
        large: Boolean,
        size: Int,
        defaultResourceId: Int = R.drawable.unknown_album,
        decodeCap: Int = Int.MAX_VALUE,
        keepOld: Boolean = false,
        onResult: ((Boolean) -> Unit)? = null
    ): Job {
        // A rebound row must not get the cover of its previous item when that load finishes late.
        (view?.getTag(R.id.cover_load_job) as? Job)?.cancel()
        // At once when called on the main thread: a cover that is in memory is then there in the
        // first frame, with no placeholder and no second drawing of the row.
        val job = launch(Dispatchers.Main.immediate) {
            loadImage(
                view,
                entry?.coverArt,
                FileUtil.getAlbumArtKey(entry, large),
                large,
                size,
                defaultResourceId,
                decodeCap,
                phoneKeyOf(entry),
                keepOld,
                onResult
            )
        }
        view?.setTag(R.id.cover_load_job, job)
        return job
    }

    /**
     * Load the cover of a given entry into an ImageView
     */
    @JvmOverloads
    @Suppress("LongParameterList", "ComplexCondition")
    fun loadImage(
        view: View?,
        id: String?,
        key: String?,
        large: Boolean,
        size: Int,
        defaultResourceId: Int = R.drawable.unknown_album,
        decodeCap: Int = Int.MAX_VALUE,
        phoneKey: String? = null,
        keepOld: Boolean = false,
        onResult: ((Boolean) -> Unit)? = null
    ) {
        val requestedSize = resolveSize(size, large)

        if (id != null && key != null && id.isNotEmpty() && view is ImageView) {
            val request = ImageRequest.CoverArt(
                id,
                key,
                view,
                requestedSize,
                placeHolderDrawableRes = defaultResourceId,
                errorDrawableRes = defaultResourceId,
                decodeCap = decodeCap,
                phoneKey = phoneKey,
                keepOld = keepOld,
                onResult = onResult
            )
            load(request)
        } else if (view is ImageView) {
            // No cover id at all is normal, not a failure to retry.
            view.setImageResource(defaultResourceId)
            onResult?.invoke(true)
        }
    }

    /** Shows a [picture] made in the app, instead of any cover that is still on its way. */
    fun showPicture(view: ImageView, picture: Bitmap) {
        (view.getTag(R.id.cover_load_job) as? Job)?.cancel()
        view.dispose()
        view.setImageBitmap(picture)
    }

    /**
     * Load the avatar of a given user into an ImageView
     */
    fun loadAvatarImage(view: ImageView, username: String) {
        if (username.isNotEmpty()) {
            val request = ImageRequest.Avatar(
                username,
                view,
                placeHolderDrawableRes = R.drawable.ic_contact_picture,
                errorDrawableRes = R.drawable.ic_contact_picture
            )
            load(request)
        } else {
            view.setImageResource(R.drawable.ic_contact_picture)
        }
    }

    fun cacheArtistPicture(artist: Artist) {
        if (artist.coverArt == null) return
        val key = FileUtil.getArtistArtKey(artist.name, false)
        val file = FileUtil.getAlbumArtFile(key)
        downloadCoverArt(artist.coverArt!!, file)
    }

    /**
     * Download a cover art file of a Track and cache it on disk
     */
    fun downloadCoverArt(track: Track) {
        if (track.coverArt == null) return
        downloadCoverArt(track.coverArt!!, FileUtil.getAlbumArtFile(track))
    }

    fun downloadCoverArt(id: String, file: String) = launch {
        if (id.isBlank()) return@launch
        withContext(Dispatchers.IO) {
            downloadCoverArtInternal(id, file)
        }
    }

    /**
     * Blocking variant of [downloadCoverArt] for callers that need the file to exist (or
     * the download to have failed) when the call returns, e.g.
     * AlbumArtContentProvider.openFile on a Binder thread. Waits for an already running
     * download of the same file instead of starting a duplicate request.
     */
    fun downloadCoverArtBlocking(id: String, file: String) {
        if (id.isBlank()) return
        runBlocking {
            withContext(Dispatchers.IO) {
                downloadCoverArtInternal(id, file)
            }
        }
    }

    private suspend fun downloadCoverArtInternal(id: String, file: String) {
        // Return if have a cache hit
        if (File(file).exists()) return

        // Music from the SD card: the cover is read from the file, never asked from the server.
        if (isSdCoverId(id)) {
            SdCoverArt.bytes(sdCoverPath(id))?.let {
                runCatching { CoverArtFetcher.writeCoverArtFileAtomically(file, it) }
            }
            return
        }

        // If another consumer (e.g. a list row fetcher) has started caching this file,
        // wait for it to finish instead of downloading it a second time
        val alreadyInProgress = CoverArtDownloadRegistry.tryStart(file)
        if (alreadyInProgress != null) {
            alreadyInProgress.await()
            return
        }

        try {
            // Always download the large size..
            val size = config.largeSize

            // Query the API
            Timber.d("Loading cover art for: %s", id)
            val response = API.getCoverArt(id, size.toLong()).execute().toStreamResponse()

            response.throwOnFailure()

            // Check for failure
            if (response.stream == null) return

            // Write Response stream to file (atomically, so concurrent readers never
            // see a partially written file)
            val bytes = response.stream!!.use { it.readBytes() }
            CoverArtFetcher.writeCoverArtFileAtomically(file, bytes)
        } catch (all: Exception) {
            Timber.w(all)
            runCatching { File(file).delete() }
        } finally {
            CoverArtDownloadRegistry.finish(file)
        }
    }

    private fun resolveSize(requested: Int, large: Boolean): Int = if (requested <= 0) {
        if (large) config.largeSize else config.defaultSize
    } else {
        requested
    }
}

/**
 * Data classes to hold all the info we need later on to process the request
 */
sealed class ImageRequest(
    val placeHolderDrawableRes: Int? = null,
    val errorDrawableRes: Int? = null,
    val imageView: ImageView?
) {
    class CoverArt(
        val entityId: String,
        val cacheKey: String,
        imageView: ImageView?,
        val size: Int,
        placeHolderDrawableRes: Int? = null,
        errorDrawableRes: Int? = null,
        val decodeCap: Int = Int.MAX_VALUE,
        val phoneKey: String? = null,
        /** The last cover stays until the new one is there, instead of a placeholder. */
        val keepOld: Boolean = false,
        val onResult: ((Boolean) -> Unit)? = null
    ) : ImageRequest(
        placeHolderDrawableRes,
        errorDrawableRes,
        imageView
    )

    class Avatar(
        val username: String,
        imageView: ImageView,
        placeHolderDrawableRes: Int? = null,
        errorDrawableRes: Int? = null
    ) : ImageRequest(
        placeHolderDrawableRes,
        errorDrawableRes,
        imageView
    )
}

/**
 * Used to configure an instance of the ImageLoader
 */
data class ImageLoaderConfig(
    val largeSize: Int = 0,
    val defaultSize: Int = 0,
    val cacheFolder: File?
)
