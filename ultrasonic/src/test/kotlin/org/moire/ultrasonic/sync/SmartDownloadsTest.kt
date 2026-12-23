/*
 * SmartDownloadsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.sync

import android.content.Context
import android.net.ConnectivityManager
import androidx.preference.PreferenceManager
import androidx.test.core.app.ApplicationProvider
import java.io.File
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.argumentCaptor
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.doSuspendableAnswer
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.verify
import org.mockito.kotlin.whenever
import org.mockito.kotlin.wheneverBlocking
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LocalMediaCatalogDao
import org.moire.ultrasonic.data.MetaDatabase
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.TrackRef
import org.moire.ultrasonic.data.toLocalMediaCatalogEntry
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.DownloadState
import org.moire.ultrasonic.service.Mixes
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.moire.ultrasonic.util.Settings
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowNetworkInfo

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [28])
class SmartDownloadsTest {
    private val catalog: LocalMediaCatalogDao = mock()
    private val mixes: Mixes = mock()
    private val downloads: DownloadManager = mock()
    private val servers: ActiveServerProvider = mock()
    private val copies: PhoneCopies = mock()
    private lateinit var ledger: SmartLedger
    private lateinit var smart: SmartDownloads
    private lateinit var context: Context
    private var free = Long.MAX_VALUE / 2

    private fun network(type: Int) =
        shadowOf(context.getSystemService(ConnectivityManager::class.java)).setActiveNetworkInfo(
            ShadowNetworkInfo.newInstance(null, type, 0, true, true)
        )

    private fun song(id: String, size: Long = 100) =
        Track(id = id, serverId = 1, title = id, size = size, duration = 200)

    private fun ref(id: String, server: Int = 1) = TrackRef(server, id)

    @Before
    fun setUp() {
        bootstrapTestUApp()
        context = ApplicationProvider.getApplicationContext()
        Settings.preferences.edit().clear().commit()
        SmartSettings.on = true
        ledger = SmartLedger { Settings.preferences }
        val meta: MetaDatabase = mock { on { localMediaCatalogDao() } doReturn catalog }
        whenever(servers.offlineMetaDatabase).thenReturn(meta)
        whenever(servers.getSelectedServerId()).thenReturn(1)
        whenever(downloads.getDownloadState(any())).thenReturn(DownloadState.IDLE)
        wheneverBlocking { downloads.fetchNow(any(), any()) } doReturn DownloadState.PINNED
        smart = SmartDownloads(ledger, mixes, downloads, servers, copies) { free }
        network(ConnectivityManager.TYPE_WIFI)
    }

    /** A song that smart downloads fetched before, as the catalog and the disk have it. */
    private fun fetched(id: String, pinned: Boolean = true) {
        val file = File(context.cacheDir, "$id.mp3").apply { writeBytes(ByteArray(100)) }
        ledger.add(ref(id))
        whenever(catalog.get(1, id))
            .thenReturn(song(id).toLocalMediaCatalogEntry(1, file.path, pinned))
    }

    private fun library(all: List<String>, worth: List<String>) =
        whenever(mixes.worthKeeping(any()))
            .thenReturn(all.map { song(it) } to worth.map { song(it) })

    private fun run() = runBlocking { smart.run(Long.MAX_VALUE) }

    @Test
    fun `fetches what is worth it and remembers it`() {
        library(listOf("a", "b"), listOf("a"))
        assertFalse(run())
        assertEquals(setOf(ref("a")), ledger.held())
        verifyFetched("a")
    }

    @Test
    fun `looking at it and a second run forget nothing that is being fetched`() = runBlocking {
        val here = CompletableDeferred<Unit>()
        wheneverBlocking { downloads.fetchNow(any(), any()) } doSuspendableAnswer {
            here.await()
            DownloadState.PINNED
        }
        library(listOf("a"), listOf("a"))
        val first = launch { smart.run(Long.MAX_VALUE) }
        while (ledger.held().isEmpty()) delay(10)
        val second = launch { smart.run(Long.MAX_VALUE) }
        smart.held()
        delay(100)
        assertEquals(setOf(ref("a")), ledger.held())
        first.cancel()
        second.cancel()
    }

    @Test
    fun `a song that is on the phone already stays the user's`() {
        library(listOf("mine"), listOf("mine"))
        whenever(downloads.getDownloadState(any()))
            .thenReturn(DownloadState.PINNED)
        run()
        assertTrue(ledger.held().isEmpty())
        verifyBlockingNever()
    }

    @Test
    fun `drops only what it fetched itself`() {
        fetched("old")
        library(listOf("old", "mine"), emptyList())
        run()
        val gone = argumentCaptor<List<Track>>()
        runBlocking { verify(downloads).deleteAsync(gone.capture()) }
        assertEquals(listOf("old"), gone.firstValue.map { it.id })
        assertTrue(ledger.held().isEmpty())
    }

    @Test
    fun `kept by hand, a fetched song is never dropped`() {
        fetched("old")
        smart.onKeptByHand(listOf(song("old")))
        library(listOf("old"), emptyList())
        run()
        runBlocking { verify(downloads, never()).deleteAsync(any<List<Track>>()) }
    }

    @Test
    fun `a list that the server cut short deletes nothing`() {
        fetched("old")
        library(emptyList(), emptyList())
        run()
        runBlocking { verify(downloads, never()).deleteAsync(any<List<Track>>()) }
        assertEquals(setOf(ref("old")), ledger.held())
    }

    @Test
    fun `deleted by hand, it is not fetched again`() {
        fetched("a")
        smart.onDeletedByHand(listOf(song("a")))
        whenever(catalog.get(1, "a")).thenReturn(null)
        library(listOf("a"), listOf("a"))
        run()
        verifyBlockingNever()
    }

    @Test
    fun `unpinned elsewhere, it leaves the list`() {
        fetched("a", pinned = false)
        assertEquals(0, smart.held().songs)
        library(emptyList(), emptyList())
        run()
        assertTrue(ledger.held().isEmpty())
    }

    @Test
    fun `does nothing on mobile data, offline or when off`() {
        library(listOf("a"), listOf("a"))
        network(ConnectivityManager.TYPE_MOBILE)
        run()
        network(ConnectivityManager.TYPE_WIFI)
        whenever(servers.isOffline()).thenReturn(true)
        run()
        SmartSettings.on = false
        run()
        verifyBlockingNever()
    }

    @Test
    fun `leaves room on the phone for everything else`() {
        free = 1024L * 1024 * 1024 + 50
        library(listOf("a"), listOf("a"))
        run()
        verifyBlockingNever()
    }

    private fun verifyFetched(id: String) {
        val asked = argumentCaptor<Track>()
        runBlocking { verify(downloads).fetchNow(asked.capture(), any()) }
        assertEquals(id, asked.firstValue.id)
    }

    private fun verifyBlockingNever() =
        runBlocking { verify(downloads, never()).fetchNow(any(), any()) }
}

class SmartPlannerTest {
    private fun song(id: String, size: Long) = Track(id = id, size = size)

    private fun plan(held: Map<String, Long>, budget: Long, vararg worth: Track) =
        SmartPlanner.plan(worth.toList(), setOf("a", "b", "c", "old"), held, budget) { it.size!! }

    @Test
    fun `fills the room with the best first`() {
        val plan = plan(emptyMap(), 100, song("a", 60), song("b", 50), song("c", 40))
        assertEquals(listOf("a", "c"), plan.fetch.map { it.id })
    }

    @Test
    fun `a better song takes the room of a held one`() {
        val plan = plan(mapOf("b" to 60L), 100, song("a", 60), song("b", 60))
        assertEquals(listOf("a"), plan.fetch.map { it.id })
        assertEquals(setOf("b"), plan.drop)
    }

    @Test
    fun `a full phone gets its room back`() {
        assertEquals(setOf("a"), plan(mapOf("a" to 60L), -5, song("a", 60)).drop)
    }

    @Test
    fun `what the server no longer lists stays and takes its room`() {
        val plan = plan(mapOf("gone" to 80L), 100, song("a", 60))
        assertTrue(plan.fetch.isEmpty() && plan.drop.isEmpty())
    }

    @Test
    fun `a converted song is counted as small as it will be`() {
        val flac = Track(id = "a", size = 40_000_000, duration = 200)
        assertEquals(8_000_000L, SmartPlanner.estimate(flac, 320))
        assertEquals(40_000_000L, SmartPlanner.estimate(flac, 0))
        assertEquals(3_000_000L, SmartPlanner.estimate(flac.copy(size = 3_000_000), 320))
    }
}
