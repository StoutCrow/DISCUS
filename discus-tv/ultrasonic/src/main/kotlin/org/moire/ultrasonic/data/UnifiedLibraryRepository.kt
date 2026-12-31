/*
 * UnifiedLibraryRepository.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data

import java.net.URLDecoder
import java.net.URLEncoder
import java.util.Date
import kotlin.math.abs
import kotlin.random.Random
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Artist
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.Settings
import timber.log.Timber

private const val ARTIST_PREFIX = "local-sd-artist:"
private const val ALBUM_PREFIX = "local-sd-album:"
private const val UNKNOWN_ARTIST = "Unknown artist"
private const val UNKNOWN_ALBUM = "Unknown album"
private const val STARRED_CHUNK = 400

private fun enc(value: String) = URLEncoder.encode(value, "UTF-8")
private fun dec(value: String) = URLDecoder.decode(value, "UTF-8")

internal fun sdArtistId(sort: String) = ARTIST_PREFIX + enc(sort)

internal fun sdAlbumId(artistSort: String, albumSort: String) =
    ALBUM_PREFIX + enc(artistSort) + ":" + enc(albumSort)

/** True for artist and album ids made by this repository (SD-card browse entries). */
fun isSdCardId(id: String?): Boolean =
    id != null && (id.startsWith(ARTIST_PREFIX) || id.startsWith(ALBUM_PREFIX))

internal fun SdArtistRow.toArtist() = Artist(
    id = sdArtistId(sort),
    name = name?.takeIf { it.isNotBlank() } ?: UNKNOWN_ARTIST,
    albumCount = albumCount,
    coverArt = sdCoverId(samplePath)
)

internal fun SdAlbumRow.toAlbum(): Album {
    val label = album?.takeIf { it.isNotBlank() } ?: UNKNOWN_ALBUM
    return Album(
        id = sdAlbumId(artistSort, albumSort),
        parent = sdArtistId(artistSort),
        album = label,
        title = label,
        artist = artist?.takeIf { it.isNotBlank() } ?: UNKNOWN_ARTIST,
        artistId = sdArtistId(artistSort),
        songCount = songCount,
        duration = duration?.toInt(),
        coverArt = sdCoverId(samplePath)
    )
}

/** Name-based identity of a track, shared by every list that merges the two sources. */
fun trackKey(track: Track): String = if (sortKey(track.title).isEmpty()) {
    // Untitled files can't be matched by name; each stays its own entry.
    "id:${track.id}"
} else {
    listOf(track.artist, track.album, track.title).joinToString("|") { sortKey(it) }
}

/**
 * Each song of one artist once, though it may be on a single and an album, or on the phone with
 * another album name than on the server. A live or longer version differs in length and stays.
 */
fun songsOnce(songs: List<Track>): List<Track> {
    val seen = HashMap<String, MutableList<Int?>>()
    return songs.filter { song ->
        val key = if (sortKey(song.title).isEmpty()) {
            trackKey(song)
        } else {
            "${sortKey(song.artist)}|${sortKey(song.title)}"
        }
        val lengths = seen.getOrPut(key) { mutableListOf() }
        val length = song.duration
        val known = lengths.any {
            it == length || (it != null && length != null && abs(it - length) <= SAME_LENGTH_S)
        }
        if (!known) lengths += length
        !known
    }
}

private const val SAME_LENGTH_S = 3

/**
 * Runs an SD-card query. The SD card is a bonus: if its query fails (database closed, bad row),
 * the [server] list is shown unchanged instead of breaking the whole screen.
 */
@Suppress("TooGenericExceptionCaught")
internal fun <T> sdOrServer(server: T, block: () -> T): T = try {
    block()
} catch (e: Exception) {
    Timber.w(e, "SD-card query failed, showing the server list only")
    server
}

/**
 * A server album's own track list plus the SD-card tracks of the same album. [sd] are the
 * SD tracks with the album's name; only those by an artist already on the server album
 * are taken, so two different albums called "Greatest Hits" don't mix. Tracks that exist
 * on both sides stay once (the server copy). Non-track children are left untouched.
 */
internal fun mergeAlbumTracks(
    server: List<MusicDirectory.Child>,
    sd: List<Track>
): List<MusicDirectory.Child> {
    val serverTracks = server.filterIsInstance<Track>()
    if (serverTracks.isEmpty() || sd.isEmpty()) return server
    val artists = serverTracks.map { sortKey(it.artist) }.toSet()
    val known = serverTracks.map(::trackKey).toSet()
    val extra = sd.filter { sortKey(it.artist) in artists && trackKey(it) !in known }
        .distinctBy(::trackKey)
    if (extra.isEmpty()) return server
    return (server + extra).sortedWith(albumOrder)
}

/**
 * The order of the songs on an album. Files often leave out the disc of a one-disc album, so no
 * disc means the first.
 */
val albumOrder: Comparator<MusicDirectory.Child> = compareBy(
    { (it as? Track)?.discNumber?.coerceAtLeast(1) ?: 1 },
    { (it as? Track)?.track ?: 0 }
)

/**
 * Appends SD tracks to a server list (genre, starred), skipping tracks that are already
 * there, never exceeding [limit] tracks in total.
 */
internal fun mergeFlat(
    server: List<MusicDirectory.Child>,
    sd: List<Track>,
    limit: Int = Int.MAX_VALUE
): List<MusicDirectory.Child> {
    val known = server.filterIsInstance<Track>().map(::trackKey).toSet()
    val room = (limit - server.size).coerceAtLeast(0)
    return server + sd.filter { trackKey(it) !in known }.distinctBy(::trackKey).take(room)
}

/** A random list: server and SD candidates mixed, deduped, cut to [size]. */
internal fun mergeRandom(
    server: List<MusicDirectory.Child>,
    sd: List<Track>,
    size: Int,
    random: Random = Random.Default
): List<MusicDirectory.Child> = mergeFlat(server, sd).shuffled(random).take(size)

/**
 * Pure merge rules, kept free of the database so they can be unit tested. SD-card entries
 * are only added when the server list has no entry with the same normalized name, so an
 * artist or album that exists in both places shows once. See docs/local-library-design.md.
 */
internal fun mergeArtists(server: List<ArtistOrIndex>, sd: List<SdArtistRow>): List<ArtistOrIndex> {
    val known = server.map { sortKey(it.name) }.toSet()
    return server + sd.filter { it.sort !in known }.map { it.toArtist() }
}

// Navidrome fills in only the title of an album.
private fun Album.anyName() = listOf(name, album, title).firstOrNull { !it.isNullOrBlank() }

internal fun mergeAlbums(server: List<Album>, sd: List<SdAlbumRow>): List<Album> {
    val known = server.map { sortKey(it.artist) to sortKey(it.anyName()) }.toSet()
    return server + sd.filter { (it.artistSort to it.albumSort) !in known }.map { it.toAlbum() }
}

/**
 * Which SD albums a list type shows. The catalog has no play counts, ratings or release years,
 * so lists ranked by those (frequent, recent, highest, by year) fall back to alphabetical
 * rather than showing nothing; random is mixed with the server albums and cut to [size];
 * alphabetical lists are sorted as one, unless the server has more albums than it sent;
 * newest, starred and by-genre arrive already narrowed or ordered in [rows].
 */
internal fun mergeAlbumsForType(
    type: AlbumListType,
    server: List<Album>,
    rows: List<SdAlbumRow>,
    size: Int,
    random: Random = Random.Default
): List<Album> {
    val merged = mergeAlbums(server, rows)
    val letters: ((Album) -> String)? = when (type) {
        AlbumListType.SORTED_BY_NAME -> { album -> sortKey(album.anyName()) }
        AlbumListType.SORTED_BY_ARTIST -> { album -> sortKey(album.artist) }
        else -> null
    }
    // With the server's albums all here, those of the card go between them, not after.
    val complete = size <= 0 || server.size < size
    if (letters != null && rows.isNotEmpty() && complete) {
        return merged.sortedBy(letters)
    }
    val capped = if (size > 0) merged.take(size) else merged
    return if (type == AlbumListType.RANDOM) {
        val mixed = merged.shuffled(random)
        if (size > 0) mixed.take(size) else mixed
    } else {
        capped
    }
}

/**
 * Reads the SD-card catalog for the browse views (artist, album and track lists), so those
 * show server music and on-device music together. Does nothing when the user turned
 * SD-card scanning off in Settings.
 */
class UnifiedLibraryRepository(
    private val dao: SdCardLibraryDao,
    private val stars: LocalStars = LocalStars(),
    overlay: OverlayDao? = null
) {
    // The overlay is the source of truth for stars and ratings of card files; the old store is the fallback.
    private val overlayStates = overlay?.let { SdOverlayStates(it) }

    private val enabled get() = Settings.scanSdCardEnabled

    private fun List<SdCardTrackEntry>.toTracks(): List<Track> {
        val tracks = map { it.toTrack() }
        val states = overlayStates?.byPath(tracks.mapNotNull { it.path }).orEmpty()
        for (track in tracks) {
            val state = track.path?.let { states[it] }
            if (state != null) {
                track.starred = state.starred
                track.userRating = state.rating
                track.playCount = state.playCount.takeIf { it > 0 }
                track.lastPlayed = state.lastPlayedAt?.let(::Date)
            } else {
                track.starred = stars.isStarred(track.id)
            }
        }
        return tracks
    }

    /** The phone's own songs at [paths], those that are still there. */
    fun sdTracksAt(paths: List<String>): List<Track> = if (enabled) {
        sdOrServer(emptyList()) {
            dao.tracksByPaths(paths).toTracks()
        }
    } else {
        emptyList()
    }

    /** Starred card files: the overlay's, plus the old store's unless the overlay unstarred them. */
    private fun starredEntries(): List<SdCardTrackEntry> {
        val ids = stars.ids().mapNotNull(::sdMediaStoreId)
        val legacy = if (ids.isEmpty()) emptyList() else dao.tracksByMediaStoreIds(ids)
        val states = overlayStates ?: return legacy
        val known = states.byPath(legacy.map { it.path })
        val fromOverlay = states.starredPaths().chunked(STARRED_CHUNK)
            .flatMap { dao.tracksByPaths(it) }
        val kept = legacy.filter { known[it.path]?.starred != false }
        return (kept + fromOverlay).distinctBy { it.mediaStoreId }
    }

    /** Server tracks of one album, plus the SD tracks of the same album. */
    fun withSdTracksOfAlbum(server: List<MusicDirectory.Child>): List<MusicDirectory.Child> {
        if (!enabled) return server
        val first = server.firstNotNullOfOrNull { it as? Track } ?: return server
        val albumName = first.album?.takeIf { it.isNotBlank() } ?: return server
        return sdOrServer(server) {
            mergeAlbumTracks(server, dao.tracksByAlbumName(sortKey(albumName)).toTracks())
        }
    }

    /** First page of a genre list: [server] plus SD tracks of [genre]; later pages untouched. */
    fun withSdGenre(
        genre: String,
        server: List<MusicDirectory.Child>,
        count: Int,
        append: Boolean
    ): List<MusicDirectory.Child> = if (!enabled || append) {
        server
    } else {
        sdOrServer(server) {
            mergeFlat(server, dao.tracksOfGenre(sortKey(genre), count).toTracks())
        }
    }

    /**
     * The last page of the Songs list plus the SD tracks that are not in [shown], the pages
     * before it. They come last because the server sorts and pages its own songs.
     */
    fun withSdSongs(
        shown: List<MusicDirectory.Child>,
        lastPage: List<MusicDirectory.Child>
    ): List<MusicDirectory.Child> = if (enabled) {
        sdOrServer(lastPage) {
            mergeFlat(shown + lastPage, dao.all().toTracks()).drop(shown.size)
        }
    } else {
        lastPage
    }

    fun withSdStarred(server: List<MusicDirectory.Child>): List<MusicDirectory.Child> {
        if (!enabled) return server
        return sdOrServer(server) {
            val entries = starredEntries()
            if (entries.isEmpty()) server else mergeFlat(server, entries.toTracks())
        }
    }

    fun withSdRandom(server: List<MusicDirectory.Child>, size: Int): List<MusicDirectory.Child> =
        if (enabled) {
            sdOrServer(server) { mergeRandom(server, dao.randomTracks(size).toTracks(), size) }
        } else {
            server
        }
    fun withSdArtists(server: List<ArtistOrIndex>): List<ArtistOrIndex> =
        if (enabled) sdOrServer(server) { mergeArtists(server, dao.artists()) } else server

    /** Server genre names plus the genres of the SD-card files, each genre once. */
    fun withSdGenres(server: List<String>): List<String> {
        if (!enabled) return server
        val seen = server.map { sortKey(it) }.toMutableSet()
        val local = sdOrServer(emptyList()) { dao.genres() }.filter { seen.add(sortKey(it)) }
        return server + local
    }

    fun withSdAlbums(server: List<Album>): List<Album> =
        if (enabled) sdOrServer(server) { mergeAlbums(server, dao.albums()) } else server

    /**
     * Server albums of one list type plus the SD albums that make sense for it, so a
     * local-only library fills every sort order (see [mergeAlbumsForType]). [size] > 0 caps
     * the result (server albums first, except for the random list which is mixed).
     */
    fun withSdAlbums(
        server: List<Album>,
        type: AlbumListType,
        genre: String?,
        size: Int
    ): List<Album> = if (enabled) {
        sdOrServer(server) {
            val rows = when (type) {
                AlbumListType.NEWEST -> dao.albumsNewestFirst()

                AlbumListType.BY_GENRE ->
                    if (genre.isNullOrBlank()) emptyList() else dao.albumsOfGenre(sortKey(genre))

                AlbumListType.STARRED -> starredAlbumRows()

                else -> dao.albums()
            }
            mergeAlbumsForType(type, server, rows, size)
        }
    } else {
        server
    }

    private fun starredAlbumRows(): List<SdAlbumRow> {
        val entries = starredEntries()
        if (entries.isEmpty()) return emptyList()
        val keys = entries.map { it.artistSort to it.albumSort }.toSet()
        return dao.albums().filter { (it.artistSort to it.albumSort) in keys }
    }

    /** Server albums of [artistName] plus the SD-card albums of the same artist. */
    fun withSdAlbumsOfArtist(artistName: String?, server: List<Album>): List<Album> =
        if (enabled && artistName != null) {
            sdOrServer(server) { mergeAlbums(server, dao.albumsOfArtist(sortKey(artistName))) }
        } else {
            server
        }

    /**
     * Content of an SD-card artist (its albums) or album (its tracks), or null when [id]
     * isn't one of ours or scanning is off.
     */
    fun directory(id: String): MusicDirectory? {
        if (!enabled || !isSdCardId(id)) return null
        val result = MusicDirectory()
        if (id.startsWith(ARTIST_PREFIX)) {
            val artistSort = dec(id.removePrefix(ARTIST_PREFIX))
            result.addAll(dao.albumsOfArtist(artistSort).map { it.toAlbum() })
        } else {
            val (artistSort, albumSort) = id.removePrefix(ALBUM_PREFIX).split(":").map(::dec)
            result.addAll(dao.tracksOfAlbum(artistSort, albumSort).toTracks())
        }
        return result
    }
}
