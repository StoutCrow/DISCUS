package org.moire.ultrasonic.di

import android.os.Build
import androidx.core.net.toUri
import java.io.File
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import org.koin.android.ext.koin.androidContext
import org.koin.core.qualifier.named
import org.koin.dsl.module
import org.moire.ultrasonic.BuildConfig
import org.moire.ultrasonic.air.AirPlayer
import org.moire.ultrasonic.air.AirStore
import org.moire.ultrasonic.air.Airwaves
import org.moire.ultrasonic.air.AudioBooks
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LocalPlaylists
import org.moire.ultrasonic.data.LocalStars
import org.moire.ultrasonic.data.PhoneContent
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.SdCardLibraryDatabase
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.data.offlineCopy
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.toTrack
import org.moire.ultrasonic.diary.Diary
import org.moire.ultrasonic.diary.DiaryTracks
import org.moire.ultrasonic.diary.PictureFolder
import org.moire.ultrasonic.discs.Belongings
import org.moire.ultrasonic.discs.DiscDetails
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.discs.DiscFile
import org.moire.ultrasonic.discs.DiscPlayer
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.discs.DiscSides
import org.moire.ultrasonic.discs.OpenLibrary
import org.moire.ultrasonic.discs.PlayMonths
import org.moire.ultrasonic.discs.PosterSite
import org.moire.ultrasonic.discs.Posters
import org.moire.ultrasonic.discs.TitleShelf
import org.moire.ultrasonic.link.DeviceLink
import org.moire.ultrasonic.link.HandoffTracks
import org.moire.ultrasonic.link.HomeNetwork
import org.moire.ultrasonic.link.LinkMessage
import org.moire.ultrasonic.link.PairedDevices
import org.moire.ultrasonic.link.QueueReceiver
import org.moire.ultrasonic.link.QueueSender
import org.moire.ultrasonic.link.RoomGuest
import org.moire.ultrasonic.lyrics.LrcLib
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.lyrics.OnlineLyrics
import org.moire.ultrasonic.lyrics.SharedLyrics
import org.moire.ultrasonic.metadata.ArtistLookup
import org.moire.ultrasonic.metadata.LinerLookup
import org.moire.ultrasonic.metadata.LinerStore
import org.moire.ultrasonic.metadata.LookupContact
import org.moire.ultrasonic.model.DiscSources
import org.moire.ultrasonic.model.HistoryTracks
import org.moire.ultrasonic.service.AllSongs
import org.moire.ultrasonic.service.AppUpdates
import org.moire.ultrasonic.service.CarLibrary
import org.moire.ultrasonic.service.FromDisctop
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.service.LastPlayed
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.MadeLists
import org.moire.ultrasonic.service.Mixes
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PlayHistory
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueReplacer
import org.moire.ultrasonic.service.QuickActions
import org.moire.ultrasonic.service.RadioStarter
import org.moire.ultrasonic.service.RoomPlayer
import org.moire.ultrasonic.service.RoomService
import org.moire.ultrasonic.service.ScrobbleOutbox
import org.moire.ultrasonic.service.Scrobbler
import org.moire.ultrasonic.service.SharedHistory
import org.moire.ultrasonic.service.SharedQueue
import org.moire.ultrasonic.service.SmartLists
import org.moire.ultrasonic.service.SongMixer
import org.moire.ultrasonic.service.SongSource
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.sync.Outbox
import org.moire.ultrasonic.sync.OutboxProcessor
import org.moire.ultrasonic.sync.ServerConfigSource
import org.moire.ultrasonic.sync.SyncMode
import org.moire.ultrasonic.sync.syncModule
import org.moire.ultrasonic.truck.DiscusTruckPhone
import org.moire.ultrasonic.truck.MusicTruckServer
import org.moire.ultrasonic.truck.TruckList
import org.moire.ultrasonic.truck.TruckStore
import org.moire.ultrasonic.util.DocumentHistoryFolder
import org.moire.ultrasonic.util.DocumentUpdateFolder
import org.moire.ultrasonic.util.SdCardLibraryScanner
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.Util
import org.moire.ultrasonic.util.Waveforms

/**
 * Registers the SD-card local library feature (docs/local-library-design.md). Kept separate
 * from [applicationModule] since this is additive and independent of server/download state.
 */
val localLibraryModule = module {
    includes(syncModule, backupModule)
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
        val version = Util.getVersionName(androidContext()).orEmpty()
        ArtistLookup(get(), { host -> LookupContact.agent(version, host) })
    }
    single { LinerLookup(get(), LinerStore(File(androidContext().filesDir, "liner"))) }
    single {
        SharedLyrics { file ->
            HistorySharing.folder.takeIf { it.isNotEmpty() }
                ?.let { SharedLyrics.read(androidContext(), it.toUri(), file) }
        }
    }
    single { LyricsLoader(androidContext(), get(), get(), get(), get()) }
    single { LocalPlaylists(androidContext(), get(), get(), get()) }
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
    single {
        DiscShelf(
            File(androidContext().filesDir, "discs"),
            DiscDevice(HistorySharing::device, Build.MODEL.orEmpty()),
            shared = { file ->
                HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
                    DocumentHistoryFolder(androidContext(), it.toUri(), file.folder, writes = true)
                }
            }
        )
    }
    single {
        TitleShelf(
            File(androidContext().filesDir, "discs"),
            DiscDevice(HistorySharing::device, Build.MODEL.orEmpty()),
            shared = {
                HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
                    val name = DiscFile.OWNED.folder
                    DocumentHistoryFolder(androidContext(), it.toUri(), name, writes = true)
                }
            }
        )
    }
    single {
        PlayMonths {
            HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
                DocumentHistoryFolder(androidContext(), it.toUri(), DiscFile.OWNED.folder)
            }
        }
    }
    val appAgent = named("agent")
    single(appAgent) { "Discus/${Util.getVersionName(androidContext())}" }
    single { AirStore(File(androidContext().filesDir, "air")) }
    single { Airwaves(get(), get(appAgent)) }
    single { AirPlayer(androidContext(), get(), get(appAgent), get(), get()) }
    single { TruckStore(File(androidContext().filesDir, "truck.json")) }
    single {
        TruckList(
            get(),
            MusicTruckServer(get()),
            DiscusTruckPhone(get(), get(), get()) { get() },
            // The PC makes the folder with the first pick.
            folder = {
                HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
                    DocumentHistoryFolder(androidContext(), it.toUri(), DocumentHistoryFolder.TRUCK)
                }
            },
            DiscDevice(HistorySharing::device, Build.MODEL.orEmpty())
        )
    }
    single {
        val agent = "Discus/${Util.getVersionName(androidContext())} (music player for Android)"
        // Android leaves this folder out of its backups.
        Posters(PosterSite(get(), agent), File(androidContext().noBackupFilesDir, "posters"), get())
    }
    single {
        fun shared(name: String) = HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
            DocumentHistoryFolder(androidContext(), it.toUri(), name, writes = true)
        }
        Diary(
            File(androidContext().filesDir, "diary"),
            DiscDevice(HistorySharing::device, Build.MODEL.orEmpty()),
            shared = { shared("diary") },
            sharedPictures = {
                shared("diary/pictures")?.let { folder ->
                    object : PictureFolder {
                        override fun all() = folder.addresses()
                        override fun put(name: String, bytes: ByteArray) =
                            folder.replace(name, bytes)
                        override fun delete(name: String) = folder.delete(name)
                    }
                }
            }
        )
    }
    single {
        val servers = get<ActiveServerProvider>()
        val copies = get<PhoneCopies>()
        DiaryTracks(
            service = {
                servers.getSelectedServerId().takeIf { it > 0 }
                    ?.let { get<MusicServiceFactory>().forServer(it).musicService }
            },
            onPhone = { get<SdCardLibraryDao>().all().map { it.toTrack() } },
            here = { track ->
                if (servers.isOffline()) servers.offlineCopy(track, copies) else track
            }
        )
    }
    single { OpenLibrary(get(), get(appAgent)) }
    single {
        Belongings(
            File(androidContext().filesDir, "discs"),
            DiscDevice(HistorySharing::device, Build.MODEL.orEmpty()),
            shared = {
                HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
                    val name = DiscFile.OWNED.folder
                    DocumentHistoryFolder(androidContext(), it.toUri(), name, writes = true)
                }
            }
        )
    }
    single {
        fun shared(name: String, writes: Boolean) =
            HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
                DocumentHistoryFolder(androidContext(), it.toUri(), name, writes)
            }
        val discs = DiscFile.OWNED.folder
        DiscDetails(
            File(androidContext().filesDir, "discs"),
            DiscDevice(HistorySharing::device, Build.MODEL.orEmpty()),
            shared = { shared(discs, writes = true) },
            // Only Disctop puts photos there.
            photos = { shared("$discs/photos", writes = false)?.addresses() }
        )
    }
    single { AudioBooks(androidContext(), File(androidContext().filesDir, "air"), get()) }
    single { DiscSources(get(), get(), get(), get(), get(), get(), get(), get(), get(), get()) }
    single {
        Scrobbler(
            get(),
            get(),
            outbox = ScrobbleOutbox(inject<Outbox>(), inject<OutboxProcessor>()),
            onServer = { path, server -> get<OverlayDao>().serverSongOf(path, "$server") }
        )
    }
    single {
        DiscPlayer(
            DiscSides(Settings::preferences),
            DiscPlayer.Reports(get<PlayHistory>()::record, get<Scrobbler>()::submit),
            pauseMusic = {
                val playback = get<PlaybackRepository>()
                if (playback.snapshot.value.isPlaying) playback.pause()
            },
            CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
        )
    }
    single { SmartLists(get(), get(), get(), get()) }
    single {
        MadeLists(
            get(),
            get(),
            pictures = {
                HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
                    DocumentHistoryFolder(androidContext(), it.toUri(), DocumentHistoryFolder.TAPES)
                }
            },
            cache = File(androidContext().cacheDir, "tapes")
        )
    }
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
    single { QuickActions(androidContext(), get(), get(), get(), get(), get()) }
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
    single { SongSource(get(), get(), get()) }
    single {
        val playback = get<PlaybackRepository>()
        val tracks = get<HandoffTracks>()
        RoomGuest(
            get<DeviceLink>(),
            RoomGuest.Own(
                pause = playback::pause,
                isPlaying = playback.snapshot.map { it.isPlaying },
                find = { songs -> withContext(Dispatchers.IO) { tracks.find(songs) } },
                sound = { onTaken -> RoomPlayer(androidContext(), get(), onTaken) },
                open = { RoomService.open(androidContext()) }
            ),
            LinkMessage::clock
        )
    }
    single { QueueSender(get(), get(), get(), leaveRoom = { get<RoomGuest>().leave() }) }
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
