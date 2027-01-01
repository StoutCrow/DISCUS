/*
 * LibraryMirror.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import android.content.SharedPreferences
import androidx.core.content.edit
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.MetaDatabase
import org.moire.ultrasonic.data.MirrorPlaylist
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.service.MusicService

/** Where a mirror pass of one server stands. [offset] < 0: no pass in progress. */
data class MirrorCursor(
    val offset: Int = -1,
    val full: Boolean = false,
    val lastComplete: Long = 0,
    val lastFull: Long = 0
) {
    val mirrored: Boolean get() = lastComplete > 0
}

interface MirrorProgress {
    fun get(serverId: Int): MirrorCursor
    fun put(serverId: Int, cursor: MirrorCursor)
}

/** The cursor in the app preferences, one set of keys per server. */
class PrefsMirrorProgress(private val prefs: () -> SharedPreferences) : MirrorProgress {
    override fun get(serverId: Int): MirrorCursor = prefs().let {
        MirrorCursor(
            it.getInt("mirror_${serverId}_offset", -1),
            it.getBoolean("mirror_${serverId}_full", false),
            it.getLong("mirror_${serverId}_lastComplete", 0),
            it.getLong("mirror_${serverId}_lastFull", 0)
        )
    }

    override fun put(serverId: Int, cursor: MirrorCursor) = prefs().edit {
        putInt("mirror_${serverId}_offset", cursor.offset)
        putBoolean("mirror_${serverId}_full", cursor.full)
        putLong("mirror_${serverId}_lastComplete", cursor.lastComplete)
        putLong("mirror_${serverId}_lastFull", cursor.lastFull)
    }
}

data class MirrorResult(
    val done: Boolean,
    val albumsFetched: Int = 0,
    val albumsDeleted: Int = 0,
    val playlistsFetched: Int = 0
)

/**
 * Copies one server's artists, albums, songs and playlists into its [MetaDatabase], so browse
 * and search work from the device. Incremental: an album's songs are fetched again only when
 * the album looks different (or its song rows are missing), a playlist only when its change
 * stamp or size differs. Once a week a pass fetches everything again, which is the only way
 * ratings and stars set in other clients reach the song rows.
 *
 * Resumable: the album page offset is saved after every page, and [run] stops between albums
 * when asked, so a first pass over a big library spreads over several worker runs.
 * The rows hold only what the server said; device edits reach them after the server accepted
 * them. Blocking: call off the main thread.
 */
class LibraryMirror(
    private val db: MetaDatabase,
    private val service: MusicService,
    private val serverId: Int,
    private val progress: MirrorProgress,
    /** Playlists with a change waiting in the outbox: their device version is kept. */
    private val pendingPlaylists: () -> Set<String> = { emptySet() },
    private val clock: () -> Long = System::currentTimeMillis
) {
    fun run(shouldStop: () -> Boolean = { false }): MirrorResult {
        var cursor = progress.get(serverId)
        val now = clock()
        if (cursor.offset < 0) {
            // The first pass fetches everything anyway (nothing is stored), without re-fetching
            // a page it already did when it resumes.
            val due = cursor.mirrored && now - cursor.lastFull >= FULL_EVERY_MS
            cursor = cursor.copy(offset = 0, full = due)
            db.artistDao().replaceAll(service.getArtists(true))
            progress.put(serverId, cursor)
        }
        val guess = albumsExpected(cursor)
        var fetched = 0
        while (true) {
            val page = service.getAlbumList2(
                AlbumListType.SORTED_BY_NAME,
                PAGE,
                cursor.offset,
                null,
                null
            )
            val stored = db.albumDao().byIds(page.map { it.id }).associateBy { it.id }
            val counts = db.trackDao().countsByAlbum(page.map { it.id })
                .associate { it.albumId to it.count }
            val finished = ArrayList<Album>(page.size)
            val total = albumsInAll(cursor.offset + page.size, page.size < PAGE, guess)
            for (album in page) {
                SyncStatus.show(SyncStage.ALBUMS, cursor.offset + finished.size, total)
                if (shouldStop()) {
                    db.albumDao().upsert(finished)
                    return MirrorResult(false, fetched)
                }
                if (cursor.full || needsSongs(album, stored[album.id], counts[album.id] ?: 0)) {
                    val songs = service.getAlbumAsDir(album.id, album.title, true).getTracks()
                    db.trackDao().replaceAlbum(serverId, album.id, songs)
                    fetched++
                }
                finished += album
            }
            // The album row is the "done" mark, so it is written after its songs.
            db.albumDao().upsert(finished)
            cursor = cursor.copy(offset = cursor.offset + page.size)
            progress.put(serverId, cursor)
            if (page.size < PAGE) break
        }
        val playlists = mirrorPlaylists(cursor.full)
        val deleted = deleteGoneAlbums()
        progress.put(
            serverId,
            MirrorCursor(
                offset = -1,
                full = false,
                lastComplete = clock(),
                lastFull = if (cursor.full || !cursor.mirrored) now else cursor.lastFull
            )
        )
        return MirrorResult(true, fetched, deleted, playlists)
    }

    /** The server has no count of its albums: what it had last time, or what its artists have. */
    private fun albumsExpected(cursor: MirrorCursor): Int = if (cursor.mirrored) {
        db.albumDao().allIds().size
    } else {
        db.artistDao().get().sumOf { it.albumCount ?: 0L }.toInt()
    }

    /** Playlists only (pull to refresh): fetches the lists whose stamp or size changed. */
    fun refreshPlaylists(): Int = mirrorPlaylists(false)

    private fun mirrorPlaylists(full: Boolean): Int {
        val dao = db.mirrorPlaylistDao()
        val remote = service.getPlaylists(true)
        val pending = pendingPlaylists()
        val stale = remote.filter { p ->
            val old = dao.playlist(p.id)
            val same = old != null && p.changed.isNotEmpty() && old.changed == p.changed &&
                old.songCount.toString() == p.songCount && old.name == p.name
            p.id !in pending && (full || !same)
        }
        for ((i, p) in stale.withIndex()) {
            SyncStatus.show(SyncStage.PLAYLISTS, i, stale.size)
            val songs = service.getPlaylist(p.id, p.name).getTracks()
            db.trackDao().upsert(songs)
            dao.replace(MirrorPlaylist.of(p), songs.map { it.id })
        }
        val fetched = stale.size
        val remoteIds = remote.mapTo(HashSet()) { it.id }
        dao.playlists().filter {
            it.id !in remoteIds && it.id !in pending && !it.id.startsWith(NEW_PLAYLIST_PREFIX)
        }.forEach { dao.delete(it.id) }
        return fetched
    }

    /** One cheap listing of all album ids; anything stored that the server no longer has goes. */
    private fun deleteGoneAlbums(): Int {
        val remote = HashSet<String>()
        var offset = 0
        while (true) {
            val page = service.getAlbumList2(AlbumListType.SORTED_BY_NAME, PAGE, offset, null, null)
            page.mapTo(remote) { it.id }
            offset += page.size
            if (page.size < PAGE) break
        }
        // An empty answer is more likely a server hiccup than an empty library.
        if (remote.isEmpty()) return 0
        val gone = db.albumDao().allIds().filter { it !in remote }
        gone.chunked(CHUNK).forEach {
            db.trackDao().deleteByAlbums(it)
            db.albumDao().deleteByIds(it)
        }
        return gone.size
    }

    companion object {
        const val PAGE = 500
        private const val CHUNK = 500
        const val FULL_EVERY_MS = 7L * 24 * 60 * 60 * 1000

        /** The last page tells it exactly; before it [guess] does, if it can still be right. */
        fun albumsInAll(seen: Int, lastPage: Boolean, guess: Int): Int = when {
            lastPage -> seen
            guess > seen -> guess
            else -> 0
        }

        /** Id prefix of a playlist made on the device that the server has not confirmed yet. */
        const val NEW_PLAYLIST_PREFIX = "new-"

        /**
         * True when the stored album differs from the server's or has no song rows. Rows are not
         * compared with songCount: duplicate copies of a song are stored once, so a library with
         * duplicates never matched and every pass fetched every album again.
         */
        fun needsSongs(remote: Album, stored: Album?, songRows: Int): Boolean = stored == null ||
            stored.title != remote.title ||
            stored.artist != remote.artist ||
            stored.songCount != remote.songCount ||
            stored.duration != remote.duration ||
            stored.created != remote.created ||
            stored.coverArt != remote.coverArt ||
            stored.year != remote.year ||
            (songRows == 0 && (remote.songCount ?: 0L) > 0)
    }
}
