/*
 * ArtworkBitmapLoader.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.imageloader

import android.annotation.SuppressLint
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import androidx.core.content.ContextCompat
import androidx.core.graphics.drawable.toBitmap
import androidx.media3.common.util.BitmapLoader
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture
import com.google.common.util.concurrent.ListeningExecutorService
import com.google.common.util.concurrent.MoreExecutors
import java.io.IOException
import java.util.concurrent.Executors
import org.moire.ultrasonic.R
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.subsonic.ImageLoaderProvider

@SuppressLint("UnsafeOptInUsageError")
class ArtworkBitmapLoader(private val imageLoaderProvider: ImageLoaderProvider) : BitmapLoader {

    private val executorService: ListeningExecutorService by lazy {
        MoreExecutors.listeningDecorator(
            Executors.newSingleThreadExecutor()
        )
    }

    override fun supportsMimeType(mimeType: String): Boolean {
        // TODO: Implement?
        return true
    }

    override fun decodeBitmap(data: ByteArray): ListenableFuture<Bitmap> =
        executorService.submit<Bitmap> {
            decode(
                data
            )
        }

    override fun loadBitmap(uri: Uri): ListenableFuture<Bitmap> = load(uri)

    private fun decode(data: ByteArray): Bitmap {
        val bitmap = BitmapFactory.decodeByteArray(data, 0, data.size)
        return bitmap ?: throw IllegalArgumentException("Could not decode bitmap")
    }

    @Throws(IOException::class)
    private fun load(uri: Uri): ListenableFuture<Bitmap> {
        val parts = uri.path?.trim('/')?.split('|')

        require(parts!!.count() == 2) { "Invalid bitmap Uri" }
        // A track without cover art is normal: give the notification the placeholder, not an error.
        return Futures.catching(
            imageLoaderProvider.getImageLoader().getImage(parts[0], parts[1], false, 0),
            Exception::class.java,
            { placeholder() },
            executorService
        )
    }

    private fun placeholder(): Bitmap {
        val drawable = checkNotNull(
            ContextCompat.getDrawable(UApp.applicationContext(), R.drawable.unknown_album)
        )
        return drawable.toBitmap(PLACEHOLDER_PX, PLACEHOLDER_PX)
    }

    private companion object {
        const val PLACEHOLDER_PX = 256
    }
}
