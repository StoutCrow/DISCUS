/*
 * CoverArtFetcher.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.imageloader

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import coil3.asImage
import coil3.decode.DataSource
import coil3.decode.ImageSource
import coil3.fetch.FetchResult
import coil3.fetch.Fetcher
import coil3.fetch.ImageFetchResult
import coil3.fetch.SourceFetchResult
import coil3.key.Keyer
import coil3.request.Options
import java.io.ByteArrayInputStream
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.util.Collections
import okio.buffer
import okio.source
import org.moire.ultrasonic.api.subsonic.SubsonicAPIClient
import org.moire.ultrasonic.data.isSdCoverId
import org.moire.ultrasonic.data.sdCoverPath
import org.moire.ultrasonic.util.ArtworkCache
import org.moire.ultrasonic.util.FileUtil
import org.moire.ultrasonic.util.FileUtil.SUFFIX_LARGE
import org.moire.ultrasonic.util.FileUtil.SUFFIX_SMALL
import org.moire.ultrasonic.util.SdCoverArt
import org.moire.ultrasonic.util.Util
import timber.log.Timber

/**
 * @property decodeCap largest size the bitmap is decoded at (Simple mode keeps covers small).
 * It never changes what is downloaded or stored on disk, only the decoded copy in memory.
 * @property hardware decode into a GPU-only bitmap (no second copy in the native heap). Only for
 * requests whose result is drawn in an ImageView: such bitmaps cannot be read back by code.
 * @property phoneKey for a server song: what its copy on the phone is found by (PhoneCopies).
 */
data class CoverArtRequest(
    val id: String,
    val cacheKey: String,
    val size: Int,
    val decodeCap: Int = Int.MAX_VALUE,
    val hardware: Boolean = false,
    val phoneKey: String? = null
) {
    val decodeSize: Int
        get() = when {
            decodeCap == Int.MAX_VALUE -> size
            size > 0 -> minOf(size, decodeCap)
            else -> decodeCap
        }
}

class CoverArtKeyer : Keyer<CoverArtRequest> {
    // The decode size is part of the key, so a mode switch doesn't reuse the other mode's bitmap.
    // A hardware bitmap must never be served to code that reads pixels, so it has its own key.
    override fun key(data: CoverArtRequest, options: Options): String? {
        val capped = if (data.decodeCap ==
            Int.MAX_VALUE
        ) {
            data.cacheKey
        } else {
            "${data.cacheKey}@${data.decodeCap}"
        }
        return if (data.hardware) "$capped#hw" else capped
    }
}

class CoverArtFetcher(
    private val coverArtRequest: CoverArtRequest,
    private val options: Options,
    private val client: SubsonicAPIClient,
    private val phoneCopy: (key: String) -> String?
) : Fetcher {
    override suspend fun fetch(): FetchResult {
        // Music from the SD card has no server cover: read it from the file itself.
        if (isSdCoverId(coverArtRequest.id)) return fetchLocal(sdCoverPath(coverArtRequest.id))

        // Check the cache and the phone before sending out a network request
        (getCachedImage() ?: fetchPhoneCopy())?.let { return it }

        // If the other size variant of this image is currently being downloaded (e.g. the
        // offline cache task prefetches the large cover while a list row wants the small
        // one), wait for it: afterwards the cache fallback above can serve the request
        // without issuing a second network request.
        awaitInFlightDownload(counterpartFile())
        getCachedImage()?.let { return it }

        // Download the image ourselves. If another consumer is already downloading the
        // exact same file, wait for it and re-check the cache instead of downloading it
        // twice.
        val file = FileUtil.getAlbumArtFile(coverArtRequest.cacheKey)
        while (true) {
            val inFlight = CoverArtDownloadRegistry.tryStart(file) ?: break
            inFlight.await()
            getCachedImage()?.let { return it }
        }

        try {
            // Try to fetch the image from the API
            // Inverted call order, because Mockito has problems with chained calls.
            val response = client.toStreamResponse(
                client.api.getCoverArt(
                    coverArtRequest.id,
                    coverArtRequest.size.toLong()
                ).execute()
            )

            // Handle the response
            if (!response.hasError() && response.stream != null) {
                // Persist the image so that later requests - including retried requests
                // from rows that were cancelled after scrolling out of view - are served
                // from disk instead of downloading the image from the network again.
                val bytes = response.stream!!.use { it.readBytes() }
                runCatching { writeCoverArtFileAtomically(file, bytes) }.onFailure {
                    Timber.w(it, "Could not cache cover art to %s", file)
                }

                return SourceFetchResult(
                    ImageSource(ByteArrayInputStream(bytes).source().buffer(), options.fileSystem),
                    null,
                    DataSource.NETWORK
                )
            }

            // Throw an error if still not successful
            throw IOException("${response.apiError}")
        } finally {
            CoverArtDownloadRegistry.finish(file)
        }
    }

    /** The same song on the phone has the cover inside: quicker, and there without a network. */
    private fun fetchPhoneCopy(): FetchResult? = coverArtRequest.phoneKey?.let(phoneCopy)
        ?.let { runCatching { fetchLocal(it) }.getOrNull() }

    private fun fetchLocal(path: String): FetchResult {
        // Reading the picture out of the tags is slow (MediaMetadataRetriever), and it used to
        // repeat each time a row scrolled back in: keep the extracted picture in the cover cache.
        getCachedImage()?.let { return it }
        val bytes = localPictureBytes(path) ?: throw IOException("No cover art for $path")
        runCatching {
            writeCoverArtFileAtomically(FileUtil.getAlbumArtFile(coverArtRequest.cacheKey), bytes)
        }.onFailure { Timber.w(it, "Could not cache local cover art of %s", path) }
        val bitmap = decodeSampled(bytes, coverArtRequest.decodeSize, coverArtRequest.hardware)
            ?: throw IOException("Unreadable cover art for $path")
        return ImageFetchResult(bitmap.asImage(), false, DataSource.DISK)
    }

    private fun localPictureBytes(path: String): ByteArray? {
        val key = noCoverKey(path)
        if (noLocalCover.containsKey(key)) return null
        return SdCoverArt.bytes(path).also { if (it == null) noLocalCover[key] = true }
    }

    /**
     * Waits for a download of [file] that is currently running in another consumer, if any.
     */
    private fun awaitInFlightDownload(file: String?) {
        if (file == null) return
        CoverArtDownloadRegistry.inFlight(file)?.let { it.await() }
    }

    /**
     * Returns the cache file of the same cover art in the other size variant (small <->
     * large), or null if this request's key does not carry a size suffix.
     */
    private fun counterpartFile(): String? {
        val counterpartKey = when {
            coverArtRequest.cacheKey.endsWith(SUFFIX_SMALL) ->
                coverArtRequest.cacheKey.replace(SUFFIX_SMALL, SUFFIX_LARGE)

            coverArtRequest.cacheKey.endsWith(SUFFIX_LARGE) ->
                coverArtRequest.cacheKey.replace(SUFFIX_LARGE, SUFFIX_SMALL)

            else -> return null
        }
        return FileUtil.getAlbumArtFile(counterpartKey)
    }

    private fun getCachedImage(): FetchResult? {
        val result = getCachedImage(coverArtRequest.cacheKey)
        if (result != null) return result
        // The image wasn't cached, check if a large version is cached that we can later downsize.
        val largeKey = coverArtRequest.cacheKey.replace(SUFFIX_SMALL, SUFFIX_LARGE)
        if (largeKey == coverArtRequest.cacheKey) {
            // We were already checking for the large image, nothing found in the cache.
            return null
        }
        // Check for the large size in the cache.
        return getCachedImage(largeKey)
    }

    private fun getCachedImage(cacheKey: String): FetchResult? {
        val bitmap = getAlbumArtBitmapFromDisk(cacheKey, coverArtRequest.decodeSize) ?: return null
        return ImageFetchResult(
            bitmap.asImage(),
            false,
            DataSource.DISK
        )
    }

    private fun getAlbumArtBitmapFromDisk(filename: String, size: Int?): Bitmap? {
        val albumArtFile = FileUtil.getAlbumArtFile(filename)
        val bitmap: Bitmap? = null
        if (File(albumArtFile).exists()) {
            ArtworkCache.touch(File(albumArtFile))
            return getBitmapFromDisk(albumArtFile, size, bitmap)
        }
        return null
    }

    private fun getBitmapFromDisk(path: String, size: Int?, bitmap: Bitmap?): Bitmap? {
        var bitmap1 = bitmap
        val opt = BitmapFactory.Options()
        if (coverArtRequest.hardware) opt.inPreferredConfig = Bitmap.Config.HARDWARE
        if (size != null && size > 0) {
            // With this flag we only calculate the size first
            opt.inJustDecodeBounds = true

            // Decode the size
            BitmapFactory.decodeFile(path, opt)

            // Now set the remaining flags
            opt.inSampleSize = Util.calculateInSampleSize(
                opt,
                size,
                Util.getScaledHeight(opt.outHeight.toDouble(), opt.outWidth.toDouble(), size)
            )

            // Enable real decoding
            opt.inJustDecodeBounds = false
        }
        try {
            bitmap1 = BitmapFactory.decodeFile(path, opt)
            if (bitmap1 == null && coverArtRequest.hardware) {
                // The GPU copy could not be made: decode the plain way instead of re-downloading.
                opt.inPreferredConfig = Bitmap.Config.ARGB_8888
                bitmap1 = BitmapFactory.decodeFile(path, opt)
            }
        } catch (expected: Exception) {
            Timber.e(expected, "Exception in BitmapFactory.decodeFile()")
        }
        return bitmap1
    }

    /**
     * The client is resolved lazily through [clientProvider] at request time, because the
     * SubsonicAPIClient is regenerated whenever the active server changes.
     */
    class Factory(
        private val phoneCopy: (key: String) -> String? = { null },
        private val clientProvider: () -> SubsonicAPIClient
    ) : Fetcher.Factory<CoverArtRequest> {
        override fun create(
            data: CoverArtRequest,
            options: Options,
            imageLoader: coil3.ImageLoader
        ): Fetcher = CoverArtFetcher(data, options, clientProvider(), phoneCopy)
    }

    companion object {
        private const val NO_COVER_MEMORY = 512

        /** Local files known to have no picture, so scrolling past them does not probe again. */
        private val noLocalCover: MutableMap<String, Boolean> = Collections.synchronizedMap(
            object : LinkedHashMap<String, Boolean>(NO_COVER_MEMORY, 0.75f, true) {
                override fun removeEldestEntry(eldest: MutableMap.MutableEntry<String, Boolean>) =
                    size > NO_COVER_MEMORY
            }
        )

        /**
         * Identity of a "no picture" answer: the file and its folder with their modification
         * times, so retagging the file or dropping a folder.jpg next to it asks again.
         */
        internal fun noCoverKey(path: String): String {
            val file = File(path)
            return "$path|${file.lastModified()}|${file.parentFile?.lastModified() ?: 0L}"
        }

        /** Decodes [bytes] at roughly [size] pixels (or full size when [size] is not positive). */
        internal fun decodeSampled(
            bytes: ByteArray,
            size: Int,
            hardware: Boolean = false
        ): Bitmap? {
            val opt = BitmapFactory.Options()
            if (hardware) opt.inPreferredConfig = Bitmap.Config.HARDWARE
            if (size > 0) {
                opt.inJustDecodeBounds = true
                BitmapFactory.decodeByteArray(bytes, 0, bytes.size, opt)
                opt.inSampleSize = Util.calculateInSampleSize(
                    opt,
                    size,
                    Util.getScaledHeight(opt.outHeight.toDouble(), opt.outWidth.toDouble(), size)
                )
                opt.inJustDecodeBounds = false
            }
            return BitmapFactory.decodeByteArray(bytes, 0, bytes.size, opt)
        }

        /**
         * Writes [bytes] to a temporary file next to [targetPath] and then atomically
         * renames it over the target, so concurrent readers never see a partially written
         * cover art file.
         */
        internal fun writeCoverArtFileAtomically(targetPath: String, bytes: ByteArray) {
            val target = File(targetPath)
            if (target.exists()) return

            val temp = File.createTempFile(target.name, ".tmp", target.parentFile)
            try {
                FileOutputStream(temp).use { it.write(bytes) }
                if (!temp.renameTo(target)) {
                    // The target appeared in the meantime or the rename failed,
                    // don't leave the temporary file behind.
                    temp.delete()
                } else {
                    ArtworkCache.noteWrite(target.parentFile)
                }
            } catch (e: IOException) {
                temp.delete()
                throw e
            }
        }
    }
}
