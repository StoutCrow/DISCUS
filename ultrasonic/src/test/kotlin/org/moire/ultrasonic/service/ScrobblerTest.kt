/*
 * ScrobblerTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.after
import org.mockito.kotlin.any
import org.mockito.kotlin.anyOrNull
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.eq
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.timeout
import org.mockito.kotlin.verify
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.domain.Track
import org.robolectric.RobolectricTestRunner

/** Every play reaches the server once: at once, or through the outbox when it can't now. */
@RunWith(RobolectricTestRunner::class)
class ScrobblerTest {
    private val servers = mock<ActiveServerProvider> { on { getSelectedServerId() } doReturn 3 }
    private val service = mock<MusicService>()
    private val factory = mock<MusicServiceFactory> { on { getMusicService() } doReturn service }
    private val outbox = mock<ScrobbleOutbox>()
    private var now = START
    private val scrobbler = Scrobbler(
        servers,
        factory,
        now = { now },
        outbox = outbox,
        onServer = { path, server -> "remote".takeIf { path == "/known.mp3" && server == 3 } }
    )

    @Before
    fun setUp() {
        bootstrapTestUApp()
    }

    @After
    fun tearDown() {
        UApp.instance = null
    }

    private fun play(track: Track) {
        scrobbler.onTrackChanged(track, playing = true)
        now += HALF_MS
        scrobbler.onPlayingChanged(false)
        // The end of the song after its pause must not count again.
        scrobbler.onTrackChanged(null, playing = false)
    }

    @Test
    fun `online a play is sent once and not kept`() {
        play(Track(id = "a", duration = LENGTH_S))
        verify(service, after(WAIT_MS)).scrobble("a", true, START)
        verify(outbox, never()).queue(any())
    }

    @Test
    fun `offline a play waits, with its own time`() {
        whenever(servers.isOffline()).thenReturn(true)
        play(Track(id = "a", duration = LENGTH_S))
        verify(outbox, after(WAIT_MS)).queue(PendingScrobble(3, "a", START))
        verify(service, never()).scrobble(any(), any(), anyOrNull())
    }

    @Test
    fun `a song of another server waits for that server`() {
        play(Track(id = "a", serverId = 5, duration = LENGTH_S))
        verify(outbox, timeout(WAIT_MS)).queue(PendingScrobble(5, "a", START))
        verify(service, never()).scrobble(any(), eq(true), anyOrNull())
    }

    @Test
    fun `a file on the phone counts for the same song on the server`() {
        play(Track(id = "local-sd:1", path = "/known.mp3", duration = LENGTH_S))
        verify(service, after(WAIT_MS)).scrobble("remote", true, START)
    }

    @Test
    fun `a file no server has is not sent`() {
        play(Track(id = "local-sd:2", path = "/own.mp3", duration = LENGTH_S))
        verify(service, after(WAIT_MS).never()).scrobble(any(), any(), anyOrNull())
        verify(outbox, never()).queue(any())
    }

    private companion object {
        const val START = 1_000_000L
        const val LENGTH_S = 200
        const val HALF_MS = 110_000L
        const val WAIT_MS = 400L
    }
}
