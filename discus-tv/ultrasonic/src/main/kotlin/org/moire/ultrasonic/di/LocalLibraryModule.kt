package org.moire.ultrasonic.di

import android.os.Build
import android.os.SystemClock
import androidx.core.net.toUri
import java.io.File
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.runBlocking
import org.koin.android.ext.koin.androidContext
import org.koin.dsl.module
import org.moire.ultrasonic.BuildConfig
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LocalPlaylists
import org.moire.ultrasonic.data.LocalStars
import org.moire.ultrasonic.data.PhoneContent
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.SdCardLibraryDatabase
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.data.offlineCopy
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.link.AudioManagerVolume
import org.moire.ultrasonic.link.DeviceLink
import org.moire.ultrasonic.link.HandoffTracks
import org.moire.ultrasonic.link.HomeNetwork
import org.moire.ultrasonic.link.PairedDevices
import org.moire.ultrasonic.link.PlayerDeck
import org.moire.ultrasonic.link.QueueReceiver
import org.moire.ultrasonic.link.QueueSender
import org.moire.ultrasonic.link.RemoteSpeaker
import org.moire.ultrasonic.link.RoomFollower
import org.moire.ultrasonic.lyrics.LrcLib
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.lyrics.OnlineLyrics
import org.moire.ultrasonic.lyrics.SharedLyrics
import org.moire.ultrasonic.metadata.ArtistLookup
import org.moire.ultrasonic.model.HistoryTracks
import org.moire.ultrasonic.service.AllSongs
import org.moire.ultrasonic.service.AppUpdates
import org.moire.ultrasonic.service.CarLibrary
import org.moire.ultrasonic.service.FromDisctop
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.service.LastPlayed
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.Mixes
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PlayHistory
import org.moire.ultrasonic.service.QueueReplacer
import org.moire.ultrasonic.service.RadioStarter
import org.moire.ultrasonic.service.SharedHistory
import org.moire.ultrasonic.service.SharedQueue
import org.moire.ultrasonic.service.SmartLists
import org.moire.ultrasonic.service.SongMixer
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.sync.ServerConfigSource
import org.moire.ultrasonic.sync.SyncMode
import org.moire.ultrasonic.sync.syncModule
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.DocumentHistoryFolder
import org.moire.ultrasonic.util.DocumentUpdateFolder
import org.moire.ultrasonic.util.SdCardLibraryScanner
import org.moire.ultrasonic.util.Util
import org.moire.ultrasonic.util.Waveforms

/**
 * Registers the SD-card local library feature (docs/local-library-design.md). Kept separate
 * from [applicationModule] since this is additive and independent of server/download state.
 */
private const val NANOS_PER_MS = 1_000_000.0

val localLibraryModule = module {
    includes(syncModule)
    single { SdCardLibraryDatabase.getInstance().sdCardLibraryDao() }
    single { SdCardLibraryScanner(get()) }
    single { LocalStars() }
    single { UnifiedLibraryRepository(get(), get(), get()) }
    single {
        // LRCLIB asks every app to name itself.
        val agent = "AndroidSubsonicPlayer/${Util.getVersionName(androidContext())}"
        OnlineLyrics(File(androidContext().filesDir, "lyrics"), LrcLib(get(), agent))
    }
    single {
        // Wikimedia also wants a contact address here, and refuses the app (403) without one.
        val agent = "Discus/${Util.getVersionName(androidContext())} (music player for Android)"
        ArtistLookup(get(), agent)
    }
    single {
        SharedLyrics { file ->
            HistorySharing.folder.takeIf { it.isNotEmpty() }
                ?.let { SharedLyrics.read(androidContext(), it.toUri(), file) }
        }
    }
    single { LyricsLoader(androidContext(), get(), get(), get(), get()) }
    single { LocalPlaylists(androidContext(), get(), get()) }
    single {
        val servers = get<ActiveServerProvider>()
        PhoneCopies(get(), offline = servers::isOffline)
    }
    single { Waveforms(androidContext(), get()) }
    single { PhoneContent(get(), get(), get()) }
    single {
        val servers = get<ActiveServerProvider>()
        val services = get<MusicServiceFactory>()
        val configs = get<ServerConfigSource>()
        Taste(
            get(),
            get(),
            Taste.Server(
                active = { servers.getSelectedServerId().takeUnless { servers.isOffline() } },
                takesChanges = { configs.config(it).mode != SyncMode.PULL_ONLY },
                service = { id -> runBlocking { services.forServer(id).musicService } }
            ),
            CoroutineScope(SupervisorJob() + Dispatchers.IO)
        )
    }
    single { CarLibrary(get(), get(), get<Taste>()::fresh, get<AllSongs>()::load) }
    single { LibraryAlbums(get(), get(), get()) }
    single {
        val servers = get<ActiveServerProvider>()
        LastPlayed(get(), get(), server = { servers.getActiveServer().id })
    }
    single { AllSongs(get(), get()) }
    single { Mixes(get(), get(), get<Taste>()::fresh) }
    single {
        SharedHistory(get(), folder = {
            HistorySharing.folder.takeIf { it.isNotEmpty() }
                ?.let { DocumentHistoryFolder(androidContext(), it.toUri()) }
        })
    }
    single {
        AppUpdates(BuildConfig.COMMIT_TIME, { DocumentUpdateFolder.picked(androidContext()) })
    }
    single {
        FromDisctop {
            HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
                DocumentHistoryFolder(androidContext(), it.toUri(), DocumentHistoryFolder.MADE)
            }
        }
    }
    single { SmartLists(get(), get(), get(), get()) }
    single { PlayHistory(get<OverlayDao>(), get<ActiveServerProvider>(), get()) }
    single { HistoryTracks(get(), get(), get()) }
    single {
        val servers = get<ActiveServerProvider>()
        val copies = get<PhoneCopies>()
        SharedQueue(
            server = servers::getSelectedServerId,
            service = { id -> get<MusicServiceFactory>().forServer(id).musicService },
            onServer = { path, id -> get<OverlayDao>().serverSongOf(path, "$id") },
            here = { track ->
                if (servers.isOffline()) servers.offlineCopy(track, copies) else track
            }
        )
    }
    single { QueueReplacer(get()) }
    single { PairedDevices() }
    single {
        val servers = get<ActiveServerProvider>()
        val copies = get<PhoneCopies>()
        HandoffTracks(
            server = servers::getSelectedServerId,
            service = { id -> get<MusicServiceFactory>().forServer(id).musicService },
            onServer = { path, id -> get<OverlayDao>().serverSongOf(path, "$id") },
            copies = copies,
            here = { track ->
                if (servers.isOffline()) servers.offlineCopy(track, copies) else track
            }
        )
    }
    single {
        val network = HomeNetwork(androidContext())
        DeviceLink(
            get(),
            DeviceLink.Me(HistorySharing::device) { Build.MODEL.orEmpty() },
            DeviceLink.Home(network::sockets, network::find),
            QueueReceiver(get(), get(), get())
        )
    }
    single {
        val scope = CoroutinePatterns.loggingScope(Dispatchers.Main)
        RoomFollower(scope, PlayerDeck(get(), get(), get())) {
            SystemClock.elapsedRealtimeNanos() / NANOS_PER_MS
        }
    }
    single {
        val scope = CoroutinePatterns.loggingScope(Dispatchers.Main)
        RemoteSpeaker(
            scope,
            get(),
            AudioManagerVolume(androidContext()),
            get<HandoffTracks>()::describe
        )
    }
    single { QueueSender(get(), get(), get()) }
    single { RadioStarter(get(), get(), get(), get(), get(), get<Taste>()::fresh) }
    single {
        val songs = get<AllSongs>()
        val services = get<MusicServiceFactory>()
        SongMixer(
            get(),
            get(),
            get(),
            SongMixer.Sources(
                songs::load,
                { SongMixer.similarOnServer(services, it) },
                get(),
                get<Taste>()::fresh
            )
        )
    }
}
