/*
 * SyncServices.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import android.content.Context
import kotlinx.coroutines.runBlocking
import org.koin.dsl.module
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.OverlayPlaylists
import org.moire.ultrasonic.data.ServerSettingDao
import org.moire.ultrasonic.data.overlay.OverlayDatabase
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.playlist.CardLibrary
import org.moire.ultrasonic.playlist.PlaylistImporter
import org.moire.ultrasonic.playlist.PlaylistLinker
import org.moire.ultrasonic.playlist.PlaylistSync
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.util.Settings
import timber.log.Timber

private const val CACHED_RATED_LIMIT = 5000

/** The user's choices on the Sync settings screen. Plain keys: no shared resource files to edit. */
object SyncSettings {
    const val KEY_PERIODIC = "syncPeriodic"
    const val KEY_WIFI_ONLY = "syncWifiOnly"
    const val KEY_READ_TAGS = "syncReadTags"
    const val KEY_POLICY = "syncPolicy"
    const val POLICY_DEVICE = "device"
    const val POLICY_SERVER = "server"

    /** Background sync every 6 hours. Off by default: the user turns it on. */
    val periodic: Boolean get() = Settings.preferences.getBoolean(KEY_PERIODIC, false)

    val wifiOnly: Boolean get() = Settings.preferences.getBoolean(KEY_WIFI_ONLY, true)

    /** Read ratings and play counts from the tags of files on the card. Off by default. */
    val readTags: Boolean get() = Settings.preferences.getBoolean(KEY_READ_TAGS, false)

    const val KEY_MIRROR = "syncMirrorLibrary"
    const val KEY_KEEP_STARRED = "syncKeepStarred"

    /** Copy the active server's whole library (metadata) to the device. Off by default. */
    val mirrorLibrary: Boolean get() = Settings.preferences.getBoolean(KEY_MIRROR, false)

    /** Keep every starred song of the active server downloaded. Off by default. */
    val keepStarred: Boolean get() = Settings.preferences.getBoolean(KEY_KEEP_STARRED, false)

    /** Who wins when both changed: the device (default) or the server. */
    val policy: String get() = Settings.preferences.getString(KEY_POLICY, POLICY_DEVICE)
        ?: POLICY_DEVICE
}

/** Reads each server's sync settings from the server list. Blocking: call off the main thread. */
class ServerSettingsConfigSource(
    private val dao: ServerSettingDao,
    private val policy: () -> String = { SyncSettings.policy }
) : ServerConfigSource {
    override fun config(serverId: Int): ServerSyncConfig {
        val setting = runBlocking { dao.findById(serverId) } ?: return ServerSyncConfig(serverId)
        return ServerSyncConfig(
            serverId = serverId,
            mode = SyncMode.parse(setting.syncMode),
            isMaster = setting.isMaster || policy() == SyncSettings.POLICY_SERVER,
            ratingSupport = setting.ratingSupport
        )
    }
}

/** Gets the server's current values. */
fun interface RemoteSnapshotSource {
    fun fetch(serverId: Int): List<RemoteSong>
}

/**
 * What the Subsonic API lets us read cheaply: the starred songs with their ratings (getStarred2),
 * plus songs this device already saw with a rating (the server's own cache, [cachedRated]). Songs
 * rated but not starred, and songs never opened here, stay invisible: no call lists them without
 * crawling the library (docs/sync-remote-snapshot.md). Un-starring done elsewhere is not visible.
 */
class StarredSnapshotSource(
    private val factory: MusicServiceFactory,
    private val cachedRated: (Int) -> List<Track> = { emptyList() }
) : RemoteSnapshotSource {
    override fun fetch(serverId: Int): List<RemoteSong> {
        val service = runBlocking { factory.forServer(serverId).musicService }
        val starred = service.getStarred2().songs
        val cached = try {
            cachedRated(serverId)
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            Timber.w(e, "Reading cached ratings failed")
            emptyList()
        }
        return merge(starred, cached)
    }

    companion object {
        /**
         * Starred songs win (they are fresh from the server). A cached song that is not starred is
         * reported with its rating only: its star state is unknown, so `starred` stays null and
         * nothing is pushed or pulled for it. Cached songs without a rating are left out, because
         * "no rating" in an old cache is not news from the server.
         */
        fun merge(starred: List<Track>, cached: List<Track>): List<RemoteSong> {
            val seen = starred.mapTo(HashSet()) { it.id }
            val extra = cached.filter { (it.userRating ?: 0) > 0 && it.id !in seen }
                .distinctBy { it.id }
            return starred.map { it.toRemoteSong(true) } + extra.map { it.toRemoteSong(null) }
        }

        private fun Track.toRemoteSong(starred: Boolean?) = RemoteSong(
            songId = id,
            identity = TrackIdentity(artist, album, title, duration, musicBrainzId, path),
            rating = userRating,
            ratingReported = userRating != null,
            starred = starred
        )
    }
}

/** Wiring for the sync feature. Included by the local library module. */
val syncModule = module {
    single { OverlayDatabase.getInstance(get<Context>()).overlayDao() }
    single { TrackKeyResolver(get()) }
    single {
        val context = get<Context>()
        Outbox(get(), onQueued = { SyncScheduler.schedulePendingOps(context) })
    }
    single<ServerConfigSource> { ServerSettingsConfigSource(get()) }
    single { RatingSync(get(), get(), get(), get()) }
    single { RatingSyncEngine(get(), get(), get(), get()) }
    single { PlaylistSync(get(), get(), get()) }
    single<MirrorProgress> { PrefsMirrorProgress { Settings.preferences } }
    single {
        val servers = get<ActiveServerProvider>()
        ServerPlaylists(get(), get(), { id -> servers.getMetaDatabaseForServer(id) })
    }
    single { KeepList { Settings.preferences } }
    single {
        val servers = get<ActiveServerProvider>()
        AutoDownload(get(), { id -> servers.getMetaDatabaseForServer(id) })
    }
    single { SmartLedger { Settings.preferences } }
    single { SmartDownloads(get(), get(), get(), get(), get()) }
    single { PlayCountPull(get(), get()) }
    single<RemoteSnapshotSource> {
        val servers = get<ActiveServerProvider>()
        val factory = get<MusicServiceFactory>()
        val progress = get<MirrorProgress>()
        MirrorSnapshotSource(
            service = { id -> runBlocking { factory.forServer(id).musicService } },
            metaDb = { id -> servers.getMetaDatabaseForServer(id) },
            overlay = get(),
            mirrored = { id -> SyncSettings.mirrorLibrary && progress.get(id).mirrored },
            fallback = StarredSnapshotSource(factory) { id ->
                servers.getMetaDatabaseForServer(id).trackDao().rated(CACHED_RATED_LIMIT)
            }
        )
    }
    single {
        val servers = get<ActiveServerProvider>()
        val factory = get<MusicServiceFactory>()
        val progress = get<MirrorProgress>()
        val edits = get<ServerPlaylists>()
        val service = { id: Int -> runBlocking { factory.forServer(id).musicService } }
        LibrarySync(
            processor = get(),
            servers = get(),
            configs = get(),
            engine = get(),
            snapshots = get(),
            playCounts = get(),
            playlistSync = get(),
            overlay = get(),
            service = service,
            metaDb = { id -> servers.getMetaDatabaseForServer(id) },
            mirrorFor = { id ->
                LibraryMirror(
                    servers.getMetaDatabaseForServer(id),
                    service(id),
                    id,
                    progress,
                    { edits.pendingIds(id) }
                )
            },
            mirrorOn = { SyncSettings.mirrorLibrary }
        )
    }
    single<OpSender> { ServerOpSender(get(), get()) }
    single { OverlayPlaylists(get(), get()) }
    single { CardLibrary(get(), get()) }
    single {
        val cards = get<CardLibrary>()
        PlaylistImporter(get(), { cards.tracks() }, { cards.musicRoots() })
    }
    single { PlaylistLinker(get()) }
    single {
        val factory = get<MusicServiceFactory>()
        CapabilityChecker(get(), { id -> factory.forServer(id).musicService })
    }
    single {
        val settings = get<ServerSettingDao>()
        val playlists = get<PlaylistSync>()
        val serverPlaylists = get<ServerPlaylists>()
        val servers = get<ActiveServerProvider>()
        OutboxProcessor(
            dao = get(),
            sender = get(),
            onUnsupported = { serverId, kind ->
                // The server has no rating method: remember it, keep the rating on the device.
                if (kind == OpKind.RATE) {
                    runBlocking {
                        settings.findById(serverId)?.let {
                            it.ratingSupport = false
                            settings.update(it)
                        }
                    }
                }
            },
            onSent = { op, createdId ->
                playlists.onSent(op, createdId)
                serverPlaylists.onSent(op, createdId)
                MirrorAfterSend.apply(servers.getMetaDatabaseForServer(op.serverId), op)
            }
        )
    }
}
