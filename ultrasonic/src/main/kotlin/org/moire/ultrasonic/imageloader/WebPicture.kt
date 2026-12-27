/*
 * WebPicture.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.imageloader

import coil3.ImageLoader
import coil3.decode.DataSource
import coil3.decode.ImageSource
import coil3.fetch.FetchResult
import coil3.fetch.Fetcher
import coil3.fetch.SourceFetchResult
import coil3.key.Keyer
import coil3.request.Options
import java.io.File
import java.io.IOException
import okhttp3.OkHttpClient
import okhttp3.Request
import okio.Buffer
import okio.ByteString.Companion.encodeUtf8
import okio.Path.Companion.toOkioPath

/** A picture at an address: of a station or podcast, or the cover of a book. */
data class WebPicture(val url: String)

class WebPictureKeyer : Keyer<WebPicture> {
    override fun key(data: WebPicture, options: Options) = data.url
}

/** Fetches it once and keeps it in [folder], which Android empties when it needs the room. */
class WebPictureFetcher(
    private val picture: WebPicture,
    private val options: Options,
    private val client: OkHttpClient,
    private val folder: File
) : Fetcher {
    override suspend fun fetch(): FetchResult {
        val file = File(folder, picture.url.encodeUtf8().sha256().hex())
        if (!file.exists()) download(file)
        return SourceFetchResult(
            ImageSource(file.toOkioPath(), options.fileSystem),
            null,
            DataSource.DISK
        )
    }

    private fun download(file: File) {
        client.newCall(Request.Builder().url(picture.url).build()).execute().use { answer ->
            if (!answer.isSuccessful) throw IOException("No picture: ${answer.code}")
            val all = Buffer()
            while (answer.body.source().read(all, CHUNK) >= 0) {
                if (all.size > LARGEST) throw IOException("Too large for a picture")
            }
            folder.mkdirs()
            val next = File.createTempFile("next", null, folder)
            next.writeBytes(all.readByteArray())
            next.renameTo(file)
        }
    }

    class Factory(private val client: () -> OkHttpClient, private val folder: () -> File) :
        Fetcher.Factory<WebPicture> {
        override fun create(data: WebPicture, options: Options, imageLoader: ImageLoader) =
            WebPictureFetcher(data, options, client(), folder())
    }

    private companion object {
        const val CHUNK = 16L * 1024
        const val LARGEST = 8L * 1024 * 1024
    }
}
