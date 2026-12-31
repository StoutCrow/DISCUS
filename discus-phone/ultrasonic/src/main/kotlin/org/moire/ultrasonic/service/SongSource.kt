/*
 * SongSource.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.annotation.SuppressLint
import androidx.media3.datasource.DataSource
import androidx.media3.datasource.ResolvingDataSource
import androidx.media3.datasource.okhttp.OkHttpDataSource
import okhttp3.Credentials
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import org.moire.ultrasonic.api.subsonic.allowSelfSignedCertificates
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.CachedDataSource
import org.moire.ultrasonic.data.PhoneCopies

/** Where a player gets the sound of a song from: this phone, else the music server. */
@SuppressLint("UnsafeOptInUsageError")
class SongSource(
    private val servers: ActiveServerProvider,
    private val services: MusicServiceFactory,
    private val copies: PhoneCopies
) {
    private val resolver = ResolvingDataSource.Resolver {
        val components = it.uri.toString().split('|')
        val id = components[0]
        val bitrate = components[1].toInt()
        val uri = services.getMusicService().getStreamUrl(id, bitrate, null)!!

        val headers = HashMap<String, String>()
        val httpUrl = uri.toHttpUrl()
        if (httpUrl.username.isNotEmpty() && httpUrl.password.isNotEmpty()) {
            headers["Authorization"] = Credentials.basic(httpUrl.username, httpUrl.password)
        }

        // Set request headers to:
        // 1. Remove icy-metadata headers set by media3 (for AirSonic to stream correctly)
        // 2. Add the Authorization header for streaming with HTTP basic auth to work
        it.buildUpon().setUri(uri).setHttpRequestHeaders(headers).build()
    }

    /**
     * CachedDataSource is the first. If it cannot find a file, it will forward to
     * ResolvingDataSource, which will create a URL through the resolver and pass it onto the
     * OkHttpDataSource.
     */
    fun factory(): DataSource.Factory {
        val client = OkHttpClient.Builder()
        if (servers.getActiveServer().allowSelfSignedCertificate) {
            client.allowSelfSignedCertificates()
        }
        val remote = ResolvingDataSource.Factory(OkHttpDataSource.Factory(client.build()), resolver)
        return CachedDataSource.Factory(remote, copies::find)
    }
}
