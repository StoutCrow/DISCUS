/*
 * PlaylistTransfer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.playlist

import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.sync.TrackIdentity
import org.moire.ultrasonic.sync.TrackKeyResolver
import org.moire.ultrasonic.sync.TrackSource

/** What importing a file would do, shown before anything is saved. */
data class ImportPreview(
    val name: String,
    val matches: List<EntryMatch>,
    val streamsIgnored: Int,
    /** Rules that were applied for this preview (empty on the first pass). */
    val rulesUsed: List<PathRule>,
    /** A folder mapping that would probably find the missing songs. Only set when some are missing. */
    val suggestedRules: List<PathRule>
) {
    val found: Int get() = matches.count { !it.isMissing && !it.needsReview }
    val needReview: Int get() = matches.count { it.needsReview }
    val missing: Int get() = matches.count { it.isMissing }

    /** The suggestion step is only offered when songs are missing and a mapping could help. */
    val offersRules: Boolean get() = missing > 0 && suggestedRules.isNotEmpty() &&
        rulesUsed.isEmpty()
}

/**
 * Reads a playlist file and saves it as a local playlist in the overlay. Blocking and heavy on a
 * big library (it resolves every card song once): call off the main thread.
 */
class PlaylistImporter(
    private val sync: PlaylistSync,
    private val library: () -> List<LibraryTrack>,
    private val musicRoots: () -> List<String>
) {
    fun preview(
        fileName: String,
        bytes: ByteArray,
        rules: List<PathRule> = emptyList()
    ): ImportPreview {
        val text = PlaylistDecoder.decode(bytes).text
        val parsed = PlaylistParser.parse(text, PlaylistFormat.fromFileName(fileName), "")
        val matches = PlaylistMatcher(library()).match(parsed.entries, rules)
        val missingPaths = matches.filter { it.isMissing }.mapNotNull { it.entry.path }
        val suggested = if (missingPaths.isEmpty()) {
            emptyList()
        } else {
            PathRules.suggest(missingPaths, musicRoots())
        }
        return ImportPreview(
            name = parsed.name?.takeIf { it.isNotBlank() } ?: fileName.substringBeforeLast('.'),
            matches = matches,
            streamsIgnored = parsed.streamsIgnored,
            rulesUsed = rules,
            suggestedRules = suggested
        )
    }

    /** Saves the playlist. Songs that need checking are kept as "missing" rows, not guessed. */
    fun save(preview: ImportPreview): Long {
        val rows = preview.matches.map {
            if (it.needsReview) EntryMatch(it.entry, null, null) else it
        }
        return sync.createLocal(preview.name, rows, preview.rulesUsed)
    }
}

/** Builds the card catalog as matcher input. Blocking. */
class CardLibrary(private val sd: SdCardLibraryDao, private val resolver: TrackKeyResolver) {
    fun tracks(): List<LibraryTrack> = sd.all().mapNotNull { entry ->
        val identity = TrackIdentity(
            artist = entry.artist,
            album = entry.album,
            title = entry.title,
            durationSec = entry.duration,
            mbid = null,
            path = entry.path
        )
        resolver.resolve(identity, TrackSource.sd(entry.volumeName, entry.path))
            ?.let { LibraryTrack(it.value, identity) }
    }

    /** `/storage/<volume>/Music`-style roots, guessed from where the catalog's files lie. */
    fun musicRoots(): List<String> = sd.all().map { it.path.substringBeforeLast('/', "") }
        .filter { it.isNotEmpty() }
        .groupingBy { it.split('/').take(ROOT_SEGMENTS).joinToString("/") }
        .eachCount().entries.sortedByDescending { it.value }.map { it.key }.take(MAX_ROOTS)

    private companion object {
        const val ROOT_SEGMENTS = 4 // "", "storage", "<volume>", "Music"
        const val MAX_ROOTS = 3
    }
}

/** Writes M3U8 text (UTF-8) for a local or a server playlist. Pure. */
object PlaylistExporter {
    fun fromTracks(name: String, tracks: List<Track>): String = PlaylistWriter.writeM3u8(
        name,
        tracks.map {
            PlaylistEntry(
                path = it.path,
                title = it.title,
                artist = it.artist,
                album = it.album,
                durationSec = it.duration,
                mbid = it.musicBrainzId,
                songId = it.id
            )
        }
    ) { it.path ?: listOfNotNull(it.artist, it.title).joinToString(" - ") }

    /** A local playlist: the file path it was imported with, else the card path, else its name. */
    fun fromLocal(dao: OverlayDao, localId: Long): Pair<String, String>? {
        val playlist = dao.playlist(localId) ?: return null
        val items = dao.playlistItems(localId)
        val pathOfKey = items.mapNotNull { it.trackKey }.distinct().chunked(CHUNK).flatMap {
            dao.sdLinksOfKeys(it)
        }.groupBy({ it.trackKey }, { it.sourceTrackId })
        val entries = items.map {
            PlaylistEntry(
                path = it.rawPath ?: it.trackKey?.let { key -> pathOfKey[key]?.firstOrNull() },
                title = it.title,
                artist = it.artist,
                album = it.album,
                durationSec = it.durationSec
            )
        }
        val text = PlaylistWriter.writeM3u8(playlist.name, entries) {
            it.path ?: listOfNotNull(it.artist, it.title).joinToString(" - ")
        }
        return playlist.name to text
    }

    /** A file name that is safe on every file system. */
    fun fileName(name: String): String {
        val clean = name.replace(Regex("[\\\\/:*?\"<>|\\p{Cntrl}]"), "_").trim().ifEmpty {
            "playlist"
        }
        return "$clean.m3u8"
    }

    private const val CHUNK = 400
}

/** What the link dry run says in numbers, for the confirm dialog. */
data class LinkSummary(
    val added: Int,
    val removed: Int,
    val deviceOnly: Int,
    /** Both lists already agree: linking changes nothing. */
    val nothingToChange: Boolean
)

fun linkSummary(plan: PlaylistPlan) = LinkSummary(
    added = plan.result.summary.added,
    removed = plan.result.summary.removed,
    deviceOnly = plan.deviceOnly,
    nothingToChange = plan.result.action == PlaylistSyncAction.NONE && plan.name == null
)

/** The "link a local playlist to a server playlist" flow: dry run first, link only after a yes. */
class PlaylistLinker(private val sync: PlaylistSync) {
    /** A server playlist with its songs, read through [service]. */
    fun snapshot(service: MusicService, remoteId: String, name: String): ServerPlaylist {
        val songs = service.getPlaylist(remoteId, name).getTracks().map {
            ServerSong(
                it.id,
                TrackIdentity(it.artist, it.album, it.title, it.duration, it.musicBrainzId, it.path)
            )
        }
        return ServerPlaylist(remoteId, name, songs)
    }

    /** Nothing is stored. Null if the local playlist is gone. */
    fun dryRun(localId: Long, serverId: Int, snapshot: ServerPlaylist): PlaylistPlan? =
        sync.planFirstLink(localId, serverId, snapshot)

    /** The user confirmed the dry run. */
    fun confirm(plan: PlaylistPlan, snapshot: ServerPlaylist) =
        sync.confirmFirstLink(plan, snapshot)

    /** Puts the server playlist back to what it was before the last push (queued). */
    fun undoLastPush(localId: Long, serverId: Int, remoteId: String): Boolean =
        sync.undoLastPush(serverId, remoteId, localId)
}
