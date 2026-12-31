/*
 * LocalPlaylists.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data

import android.content.ContentUris
import android.content.Context
import android.graphics.Bitmap
import android.provider.MediaStore
import java.io.File
import java.net.URLDecoder
import java.net.URLEncoder
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.playlist.PlaylistDecoder
import org.moire.ultrasonic.playlist.PlaylistPaths
import org.moire.ultrasonic.service.FoundList
import org.moire.ultrasonic.service.MadeLists
import org.moire.ultrasonic.service.SmartLists
import org.moire.ultrasonic.service.isMadeListId
import org.moire.ultrasonic.service.isSmartListId
import org.moire.ultrasonic.util.Settings
import timber.log.Timber

private const val LOCAL_PLAYLIST_PREFIX = "local-m3u:"
private const val SQL_CHUNK = 500

/** True for a playlist from an M3U file on this device or from Disctop's rules (read-only). */
fun isLocalPlaylistId(id: String?): Boolean =
    id != null && (id.startsWith(LOCAL_PLAYLIST_PREFIX) || isSmartListId(id) || isMadeListId(id))

/** One entry of an M3U file: the audio file's path, [title] from an #EXTINF line if any. */
data class M3uEntry(val path: String, val title: String?)

/** Reads M3U and M3U8 text. Pure, so it is tested without a device. */
object M3uParser {
    /**
     * [baseDir] is the folder of the playlist file; relative entries are resolved against it
     * and `..` is folded away. Web addresses are skipped, `\` counts as `/`.
     */
    fun parse(text: String, baseDir: String): List<M3uEntry> {
        val result = ArrayList<M3uEntry>()
        var title: String? = null
        for (raw in text.removePrefix("\uFEFF").lineSequence()) {
            val line = raw.trim()
            when {
                line.isEmpty() -> Unit

                line.startsWith("#EXTINF", ignoreCase = true) ->
                    title = line.substringAfter(',', "").trim().ifEmpty { null }

                line.startsWith("#") -> Unit

                "://" in line && !line.startsWith("file://", ignoreCase = true) -> title = null

                else -> {
                    result += M3uEntry(resolve(line, baseDir), title)
                    title = null
                }
            }
        }
        return result
    }

    /** One rule for every system: see [PlaylistPaths.resolve]. Windows drive paths stay absolute (the fix). */
    fun resolve(entry: String, baseDir: String): String = PlaylistPaths.resolve(entry, baseDir)
}

/**
 * Playlists kept as M3U/M3U8 files in the music folders of this device. They are shown next
 * to the server's playlists as read-only "Local" lists; only songs that the SD-card library
 * knows can be played. MediaStore finds the files, so no storage permission beyond the
 * audio one is needed.
 */
class LocalPlaylists(
    private val context: Context,
    private val dao: SdCardLibraryDao,
    private val smartLists: SmartLists,
    private val madeLists: MadeLists
) {
    private data class Found(val mediaId: Long, val path: String)

    fun list(): List<Playlist> {
        val smart = smartLists.list() // reads what Disctop made, too
        return madeLists.list() + smart + files()
    }

    /** Blocks; null for anything but what was put together in Disctop. */
    fun made(id: String): FoundList? = if (isMadeListId(id)) madeLists.find(id) else null

    fun picture(id: String, width: Int): Bitmap? = madeLists.picture(id, width)

    private fun files(): List<Playlist> {
        if (!Settings.scanSdCardEnabled) return emptyList()
        return find().map { found ->
            val name = File(found.path).nameWithoutExtension
            Playlist(
                id = LOCAL_PLAYLIST_PREFIX + URLEncoder.encode(found.path, "UTF-8"),
                name = name,
                comment = "Local"
            )
        }.sortedBy { it.name.lowercase() }
    }

    /** The playable tracks of a local playlist, in file order. */
    fun tracks(id: String): List<Track> {
        if (isSmartListId(id)) return smartLists.tracks(id)
        if (isMadeListId(id)) return made(id)?.songs.orEmpty()
        val path = URLDecoder.decode(id.removePrefix(LOCAL_PLAYLIST_PREFIX), "UTF-8")
        val text = read(path) ?: return emptyList()
        val entries = M3uParser.parse(text, File(path).parent.orEmpty())
        return resolveTracks(entries)
    }

    private fun resolveTracks(entries: List<M3uEntry>): List<Track> {
        val wanted = entries.map { it.path }.distinct()
        val byPath = HashMap<String, SdCardTrackEntry>()
        wanted.chunked(SQL_CHUNK).forEach { chunk ->
            dao.tracksByPaths(chunk).forEach { byPath[it.path] = it }
        }
        // Tags can differ in case or sit on another mount point of the same card.
        val lower = byPath.mapKeys { it.key.lowercase() }
        return entries.mapNotNull { entry ->
            (byPath[entry.path] ?: lower[entry.path.lowercase()])?.toTrack()
        }
    }

    private fun find(): List<Found> {
        val uri = MediaStore.Files.getContentUri(MediaStore.VOLUME_EXTERNAL)
        val found = ArrayList<Found>()

        @Suppress("DEPRECATION") // _data is the only way to resolve entries to paths
        val dataColumn = MediaStore.Files.FileColumns.DATA
        try {
            context.contentResolver.query(
                uri,
                arrayOf(MediaStore.Files.FileColumns._ID, dataColumn),
                "$dataColumn LIKE ? OR $dataColumn LIKE ?",
                arrayOf("%.m3u", "%.m3u8"),
                null
            )?.use { cursor ->
                while (cursor.moveToNext()) {
                    found += Found(cursor.getLong(0), cursor.getString(1).orEmpty())
                }
            }
        } catch (e: SecurityException) {
            Timber.w(e, "No access to playlist files")
        }
        return found.filter { it.path.isNotEmpty() }
    }

    private fun read(path: String): String? {
        val file = File(path)
        if (file.canRead()) return PlaylistDecoder.decode(file.readBytes()).text
        val match = find().firstOrNull { it.path == path } ?: return null
        val uri = ContentUris.withAppendedId(
            MediaStore.Files.getContentUri(MediaStore.VOLUME_EXTERNAL),
            match.mediaId
        )
        return context.contentResolver.openInputStream(uri)?.use {
            PlaylistDecoder.decode(it.readBytes()).text
        }
    }
}
