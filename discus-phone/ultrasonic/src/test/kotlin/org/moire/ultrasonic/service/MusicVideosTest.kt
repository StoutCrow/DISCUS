/*
 * MusicVideosTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class MusicVideosTest {

    private fun store(initial: String = ""): Pair<MusicVideos, () -> String> {
        var backing = initial
        val videos = MusicVideos(
            readText = { backing },
            writeText = { backing = it }
        )
        return videos to { backing }
    }

    @Test
    fun `canonical songKey matches across local and server copies`() {
        val localTrack = Track(
            id = "local-sd:123",
            title = "  Bohemian Rhapsody ",
            artist = "Queen",
            album = "A Night At The Opera"
        )
        val serverTrack = Track(
            id = "subsonic-999",
            title = "bohemian rhapsody",
            artist = "QUEEN ",
            album = "a night at the opera"
        )

        assertEquals(MusicVideos.songKey(localTrack), MusicVideos.songKey(serverTrack))
        assertEquals(
            "queen|a night at the opera|bohemian rhapsody",
            MusicVideos.songKey(localTrack)
        )
    }

    @Test
    fun `canonical songKey falls back to artist and title when album is absent`() {
        val track = Track(
            id = "t1",
            title = "Single Track",
            artist = "Artist Name",
            album = null
        )
        assertEquals("artist name|single track", MusicVideos.songKey(track))
    }

    @Test
    fun `local copy links and resolves for server copy of same song`() {
        val (videos, _) = store()
        val localCopy = Track(id = "sd:1", title = "Song", artist = "Band", album = "Record")
        val serverCopy = Track(id = "srv:42", title = "song", artist = "band", album = "record")

        videos.setLocalUri(localCopy, "content://media/external/video/1")

        val resolved = videos.resolvePlayable(
            serverCopy,
            canReachLocal = true,
            canReachServer = false
        )
        assertEquals(PlayableVideo.Local("content://media/external/video/1"), resolved)
    }

    @Test
    fun `both mode always prefers local first when local and server are reachable`() {
        val (videos, _) = store()
        val track = Track(id = "1", title = "Song", artist = "Band", album = "Record")

        videos.save(
            MusicVideoLink(
                songKey = MusicVideos.songKey(track),
                localUri = "content://local/video.mp4",
                serverUrl = "https://jellyfin.example/video.mp4",
                mode = VideoSourceMode.BOTH
            )
        )

        val resolved = videos.resolvePlayable(track, canReachLocal = true, canReachServer = true)
        assertEquals(PlayableVideo.Local("content://local/video.mp4"), resolved)
    }

    @Test
    fun `both mode falls back to server when local is unavailable`() {
        val (videos, _) = store()
        val track = Track(id = "1", title = "Song", artist = "Band", album = "Record")

        videos.save(
            MusicVideoLink(
                songKey = MusicVideos.songKey(track),
                localUri = "content://local/video.mp4",
                serverUrl = "https://jellyfin.example/video.mp4",
                mode = VideoSourceMode.BOTH
            )
        )

        val resolved = videos.resolvePlayable(track, canReachLocal = false, canReachServer = true)
        assertEquals(PlayableVideo.Server("https://jellyfin.example/video.mp4"), resolved)

        val missingLocalOnly = Track(id = "2", title = "Other", artist = "Band", album = "Record")
        videos.setServerUrl(
            missingLocalOnly,
            "https://jellyfin.example/other.mp4",
            VideoSourceMode.BOTH
        )
        assertEquals(
            PlayableVideo.Server("https://jellyfin.example/other.mp4"),
            videos.resolvePlayable(missingLocalOnly, canReachLocal = true, canReachServer = true)
        )
    }

    @Test
    fun `local mode does not fall back to server`() {
        val (videos, _) = store()
        val track = Track(id = "1", title = "Song", artist = "Band", album = "Record")

        videos.save(
            MusicVideoLink(
                songKey = MusicVideos.songKey(track),
                localUri = "content://local/video.mp4",
                serverUrl = "https://jellyfin.example/video.mp4",
                mode = VideoSourceMode.LOCAL
            )
        )

        assertEquals(
            PlayableVideo.Local("content://local/video.mp4"),
            videos.resolvePlayable(track, canReachLocal = true, canReachServer = true)
        )
        assertNull(videos.resolvePlayable(track, canReachLocal = false, canReachServer = true))
    }

    @Test
    fun `server mode ignores local and requires server reachability`() {
        val (videos, _) = store()
        val track = Track(id = "1", title = "Song", artist = "Band", album = "Record")

        videos.save(
            MusicVideoLink(
                songKey = MusicVideos.songKey(track),
                localUri = "content://local/video.mp4",
                serverUrl = "https://jellyfin.example/video.mp4",
                mode = VideoSourceMode.SERVER
            )
        )

        assertEquals(
            PlayableVideo.Server("https://jellyfin.example/video.mp4"),
            videos.resolvePlayable(track, canReachLocal = true, canReachServer = true)
        )
        assertNull(videos.resolvePlayable(track, canReachLocal = true, canReachServer = false))
    }

    @Test
    fun `json persistence round-trips and unlinks cleanly`() {
        val (videos, raw) = store()
        val track = Track(id = "1", title = "Song", artist = "Band", album = "Record")

        videos.setLocalUri(track, "content://local/video.mp4", VideoSourceMode.BOTH)
        videos.setServerUrl(track, "https://jellyfin.example/video.mp4")

        val reloaded = MusicVideos(readText = raw, writeText = {})
        val loaded = reloaded.get(track)
        assertNotNull(loaded)
        assertEquals("content://local/video.mp4", loaded?.localUri)
        assertEquals("https://jellyfin.example/video.mp4", loaded?.serverUrl)
        assertEquals(VideoSourceMode.BOTH, loaded?.mode)
        assertEquals("Song", loaded?.title)

        videos.unlink(track)
        assertNull(videos.get(track))
        assertEquals("", raw())
    }

    @Test
    fun `corrupt json is ignored safely`() {
        val (videos, _) = store("{not valid json")
        assertEquals(emptyList<MusicVideoLink>(), videos.list())
    }
}
