/*
 * SteamPicture.kt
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
import java.net.HttpURLConnection.HTTP_NOT_FOUND
import okhttp3.OkHttpClient
import okhttp3.Request
import okio.Path.Companion.toOkioPath

/** The upright picture that Steam has of a game; some games have none. */
data class SteamPicture(val appId: Long)

class SteamPictureKeyer : Keyer<SteamPicture> {
    override fun key(data: SteamPicture, options: Options) = "steam ${data.appId}"
}

/** Asks Steam once and keeps the picture in [folder], or an empty file when there is none. */
class SteamPictureFetcher(
    private val picture: SteamPicture,
    private val options: Options,
    private val client: OkHttpClient,
    private val folder: File
) : Fetcher {
    override suspend fun fetch(): FetchResult {
        val file = File(folder, "${picture.appId}.jpg")
        if (!file.exists()) download(file)
        if (file.length() == 0L) throw IOException("Steam has no picture of ${picture.appId}")
        return SourceFetchResult(
            ImageSource(file.toOkioPath(), options.fileSystem),
            null,
            DataSource.DISK
        )
    }

    private fun download(file: File) {
        val address = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/" +
            "${picture.appId}/library_600x900.jpg"
        client.newCall(Request.Builder().url(address).build()).execute().use { answer ->
            val isNone = answer.code == HTTP_NOT_FOUND
            if (!answer.isSuccessful && !isNone) throw IOException("Steam said ${answer.code}")
            folder.mkdirs()
            val next = File.createTempFile("next", null, folder)
            next.writeBytes(if (isNone) ByteArray(0) else answer.body.bytes())
            next.renameTo(file)
        }
    }

    class Factory(private val client: () -> OkHttpClient, private val folder: () -> File) :
        Fetcher.Factory<SteamPicture> {
        override fun create(data: SteamPicture, options: Options, imageLoader: ImageLoader) =
            SteamPictureFetcher(data, options, client(), folder())
    }
}
