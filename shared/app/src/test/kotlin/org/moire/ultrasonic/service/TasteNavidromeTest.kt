/*
 * TasteNavidromeTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import java.net.InetSocketAddress
import java.net.Socket
import org.junit.Assert.assertEquals
import org.junit.Assume.assumeTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.mock
import org.moire.ultrasonic.api.subsonic.SubsonicAPIClient
import org.moire.ultrasonic.api.subsonic.SubsonicAPIVersions
import org.moire.ultrasonic.api.subsonic.SubsonicClientConfiguration
import org.moire.ultrasonic.data.ServerSetting
import org.robolectric.RobolectricTestRunner

/** Against the throwaway Navidrome that Discus Desktop tests with; skipped when it is not running. */
@RunWith(RobolectricTestRunner::class)
class TasteNavidromeTest {
    private val service = RESTMusicService(
        SubsonicAPIClient(
            SubsonicClientConfiguration(
                "http://127.0.0.1:$PORT",
                USER,
                PASSWORD,
                SubsonicAPIVersions.V1_13_0,
                "DiscusTest"
            )
        ),
        mock(),
        ServerSetting(
            index = 1,
            name = "Test",
            url = "http://127.0.0.1:$PORT",
            userName = USER,
            password = PASSWORD,
            jukeboxByDefault = false,
            allowSelfSignedCertificate = false,
            forcePlainTextPassword = false,
            musicFolderId = null,
            minimumApiVersion = null
        )
    )

    private fun songs(mark: Mark) = service.getTasteLists()
        .filter { it.name == mark.listName }.flatMap { service.getTasteSongs(it.id) }.map { it.id }

    @Test
    fun `likes and dislikes are kept on a real server`() {
        assumeTrue(isRunning())
        service.getTasteLists().forEach { service.deletePlaylist(it.id) }
        val (a, b) = service.getRandomSongs(2).getTracks().map { it.id }

        Taste.send(service, a, Mark.LIKE)
        Taste.send(service, b, Mark.LIKE)
        Taste.send(service, b, Mark.LIKE)
        assertEquals(listOf(a, b), songs(Mark.LIKE))
        Taste.send(service, a, Mark.DISLIKE)
        assertEquals(listOf(b) to listOf(a), songs(Mark.LIKE) to songs(Mark.DISLIKE))
        assertEquals(listOf(false, false), service.getTasteLists().map { it.public ?: false })
        assertEquals(emptyList<Any>(), service.getPlaylists(true).filter { "Discus" in it.name })

        Taste.send(service, a, null)
        Taste.send(service, b, null)
        assertEquals(emptyList<String>(), songs(Mark.LIKE) + songs(Mark.DISLIKE))
        service.getTasteLists().forEach { service.deletePlaylist(it.id) }
    }

    private fun isRunning() = runCatching {
        Socket().use { it.connect(InetSocketAddress("127.0.0.1", PORT), 500) }
    }.isSuccess

    private companion object {
        const val PORT = 45331
        const val USER = "admin"
        const val PASSWORD = "discus-test"
    }
}
