/*
 * PlaybackServiceLifecycleTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.os.Bundle
import androidx.media3.common.Player
import androidx.test.core.app.ApplicationProvider
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.emptyFlow
import org.amshove.kluent.shouldNotBeNull
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.koin.core.context.startKoin
import org.koin.core.context.stopKoin
import org.koin.dsl.module
import org.mockito.Mockito.reset
import org.mockito.kotlin.any
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.times
import org.mockito.kotlin.verify
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LibraryAccessState
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.ServerSetting
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.discs.DiscPlayer
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.android.controller.ServiceController
import org.robolectric.annotation.Config

/**
 * Lifecycle smoke tests for [PlaybackService]: with the Koin graph replaced by mocks the
 * service must be able to come up (session + player + callback created, state store
 * restoring), publish its session through onGetSession, and tear everything down again
 * (persisting the final state exactly once) on onDestroy and onTaskRemoved.
 *
 * The full Koin application graph is intentionally NOT started; a minimal module with
 * mocks for the service's six injected collaborators is used instead.
 */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class PlaybackServiceLifecycleTest {

    private val activeServerProvider: ActiveServerProvider = mock()
    private val downloadManager: DownloadManager = mock()
    private val musicServiceFactory: MusicServiceFactory = mock()
    private val playbackStateSerializer: PlaybackStateSerializer = mock()
    private val ratingManager: RatingManager = mock()
    private val imageLoaderProvider: ImageLoaderProvider = mock()

    private var controller: ServiceController<PlaybackService>? = null

    @Before
    fun setUp() {
        bootstrapUApp()
        stubServerState()

        startKoin {
            modules(
                module {
                    single { activeServerProvider }
                    single { downloadManager }
                    single { musicServiceFactory }
                    single { playbackStateSerializer }
                    single { ratingManager }
                    single { imageLoaderProvider }
                    single { PhoneCopies(mock()) }
                    single { SongSource(get(), get(), get()) }
                    single { CarLibrary(mock(), mock()) { emptyList() } }
                    single { SharedQueue({ 1 }, { mock() }, { _, _ -> null }, { it }) }
                    single { FromDisctop { null } }
                    single { PlayHistory(mock(), { 1 }, SharedHistory(mock(), { null })) }
                    single { Scrobbler(get(), get()) }
                    single { mock<DiscPlayer>() }
                    single { taste() }
                    single { mock<LyricsLoader>() }
                }
            )
        }
    }

    private fun taste(): Taste {
        val dao: OverlayDao = mock { on { tasteRows() } doReturn emptyFlow() }
        return Taste(dao, mock(), mock(), CoroutineScope(Dispatchers.Unconfined))
    }

    @After
    fun tearDown() {
        stopKoin()
        UApp.instance = null
    }

    private fun bootstrapUApp(): Context = bootstrapTestUApp()

    private fun stubServerState() {
        reset(activeServerProvider)
        whenever(activeServerProvider.isOffline()).thenReturn(false)
        whenever(activeServerProvider.getActiveServer()).thenReturn(
            ServerSetting(
                id = 1,
                index = 0,
                name = "server",
                url = "https://example.com",
                userName = "user",
                password = "pass",
                jukeboxByDefault = false,
                allowSelfSignedCertificate = false,
                forcePlainTextPassword = false,
                musicFolderId = null,
                minimumApiVersion = null
            )
        )
        whenever(activeServerProvider.accessState)
            .thenReturn(MutableStateFlow(LibraryAccessState(selectedServerId = 1)))
    }

    private fun createService(): PlaybackService {
        val serviceController = Robolectric.buildService(PlaybackService::class.java).create()
        controller = serviceController
        return serviceController.get()
    }

    private fun testControllerInfo() = androidx.media3.session.MediaSession.ControllerInfo
        .createTestOnlyControllerInfo(
            "org.moire.ultrasonic.test",
            1,
            1,
            1,
            1,
            true,
            Bundle.EMPTY,
            true
        )

    @Test
    fun `onCreate builds the session and exposes it through onGetSession`() {
        val service = createService()

        val session = service.onGetSession(testControllerInfo())

        session.shouldNotBeNull()
        controller!!.destroy()
        verify(playbackStateSerializer, times(1)).serializeNow(any())
    }

    @Test
    fun `onDestroy persists the final state exactly once`() {
        createService()

        controller!!.destroy()

        verify(playbackStateSerializer, times(1)).serializeNow(any())
    }

    @Test
    fun `onTaskRemoved releases player and session when started`() {
        createService()

        controller!!.get().onTaskRemoved(null)

        // The release path persists the final player state exactly once.
        verify(playbackStateSerializer, times(1)).serializeNow(any())
    }

    @Test
    fun `a new icon colour closes the app but not the player`() {
        val service = createService()
        val oldIcon = ComponentName(service, "org.moire.ultrasonic.activity.IconPink")

        // Android closes the pages that were opened with an icon that is now off.
        service.onTaskRemoved(Intent().setComponent(oldIcon))
        verify(playbackStateSerializer, never()).serializeNow(any())

        // Swiping the app away later still stops the music.
        val icon = ComponentName(service, "org.moire.ultrasonic.activity.NavigationActivity")
        service.onTaskRemoved(Intent().setComponent(icon))
        verify(playbackStateSerializer, times(1)).serializeNow(any())
    }

    @Test
    fun `repeated create and destroy cycles do not fail`() {
        createService()
        controller!!.destroy()

        val service = createService()

        service.onGetSession(testControllerInfo()).shouldNotBeNull()
        controller!!.destroy()
        verify(playbackStateSerializer, times(2)).serializeNow(any())
    }
}
