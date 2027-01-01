/*
 * Taste.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.HeartRating
import androidx.media3.common.MediaItem
import kotlin.math.pow
import kotlin.random.Random
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.TasteRow
import org.moire.ultrasonic.data.overlay.TrackLinkRow
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.sync.NewOp
import org.moire.ultrasonic.sync.OpKind
import org.moire.ultrasonic.sync.Outbox
import timber.log.Timber

/**
 * What a listener thinks of a song, short of a heart (the star). Saved on a server as two private
 * playlists with these names, which Discus Desktop reads and writes too (its docs/likes.md).
 */
enum class Mark(val listName: String) {
    LIKE("Discus likes"),
    DISLIKE("Discus dislikes");

    companion object {
        fun named(name: String?) = entries.find { it.name == name }

        /** Whether [list] holds the marks of [user]: such a list is never shown as a playlist. */
        fun isList(list: Playlist, user: String): Boolean =
            entries.any { it.listName == list.name } &&
                (list.owner.isEmpty() || list.owner.equals(user, ignoreCase = true))
    }
}

/** All marks at one moment. A heart counts for more than any of them. */
class TasteBook(rows: List<TasteRow> = emptyList()) {
    private val byPlace = rows.associateBy { it.serverId to it.songId }
    private val byKey = rows.groupBy { it.songKey }

    /**
     * The mark on [track]. A song on the phone and the same one on a server share it, two songs
     * of a server do not.
     */
    fun of(track: Track): Mark? {
        if (track.starred) return null
        val same = byPlace[placeOf(track)]
            ?: byKey[SongMix.keyOf(track)]?.firstOrNull { isOther(it, track) }
        return same?.mark
    }

    /** 3 for a heart, 2 for a like, 0 for a dislike of this song or of a copy of it, else 1. */
    fun weight(track: Track) = weight(track.starred) { SongMix.keyOf(track) }

    /** The same for an entry of the queue, without making a [Track] of it. */
    fun weight(item: MediaItem): Int = with(item.mediaMetadata) {
        weight((userRating as? HeartRating)?.isHeart == true) {
            SongMix.keyOf(artist?.toString(), title?.toString(), item.mediaId)
        }
    }

    private inline fun weight(hearted: Boolean, key: () -> String): Int {
        if (hearted) return HEART
        if (byKey.isEmpty()) return PLAIN
        val marks = byKey[key()] ?: return PLAIN
        return if (marks.any { it.mark == Mark.DISLIKE }) NEVER else LIKED
    }

    /** What an automatic list may pick from. */
    fun wanted(tracks: List<Track>): List<Track> = tracks.filter { weight(it) != NEVER }

    fun liked(): Set<String> = byKey.filterValues { rows -> rows.all { it.mark == Mark.LIKE } }.keys

    /** Shuffled, with the better liked songs rather early and the disliked ones at the end. */
    fun shuffled(tracks: List<Track>, rng: Random = Random.Default): List<Track> {
        val keys = tracks.map { shuffleKey(weight(it), rng) }
        return tracks.indices.sortedByDescending { keys[it] }.map(tracks::get)
    }

    /** Where a shuffled list begins: with a disliked song only if there is no other. */
    fun first(tracks: List<Track>, rng: Random = Random.Default): Int =
        tracks.indices.maxBy { shuffleKey(weight(tracks[it]), rng) }

    companion object {
        const val NEVER = 0
        const val PLAIN = 1
        const val LIKED = 2
        const val HEART = 3

        /** Stands for the phone where a row names a server. */
        const val PHONE = 0

        /** Sorting by this, highest first, shuffles. */
        fun shuffleKey(weight: Int, rng: Random): Double {
            val luck = rng.nextDouble()
            return if (weight == NEVER) luck - 1 else luck.pow(1.0 / weight)
        }

        internal fun placeOf(track: Track): Pair<Int, String> =
            if (isSdTrackId(track.id) || track.serverId <= 0) {
                // The id of a file changes when the phone lists its music anew.
                PHONE to (track.path?.takeIf { isSdTrackId(track.id) } ?: track.id)
            } else {
                track.serverId to track.id
            }

        /** Whether [row] is a copy of [track]: one of them on the phone, the other on a server. */
        internal fun isOther(row: TasteRow, track: Track) =
            (row.serverId == PHONE) != (placeOf(track).first == PHONE)
    }
}

/** Likes and dislikes. They count on the phone at once; the server hears of them when it can. */
class Taste(
    private val dao: OverlayDao,
    private val outbox: Outbox,
    private val server: Server,
    scope: CoroutineScope,
    private val clock: () -> Long = System::currentTimeMillis
) {
    class Server(
        /** The server in use, or null without one. */
        val active: () -> Int?,
        /** False for a server that is only read. */
        val takesChanges: (Int) -> Boolean,
        val service: (Int) -> MusicService
    )

    val book: StateFlow<TasteBook> =
        dao.tasteRows().map(::TasteBook).stateIn(scope, SharingStarted.Eagerly, TasteBook())

    /** Puts [mark] on a song, or takes it off where it is on. A song with a heart stays so. */
    fun toggle(track: Track, mark: Mark) {
        if (track.starred) return
        set(track, mark.takeIf { TasteBook(dao.allTaste()).of(track) != mark })
    }

    /** Puts [mark] on a song, or takes its mark off. Blocks; call it off the main thread. */
    @Synchronized
    fun set(track: Track, mark: Mark?) {
        val key = SongMix.keyOf(track)
        val place = homeOf(track, key)
        val old = dao.tasteOf(key).filter { TasteBook.isOther(it, track) }
            .map { it.serverId to it.songId }
        (old + TasteBook.placeOf(track) + place).distinct().forEach { (serverId, songId) ->
            val now = mark.takeIf { serverId to songId == place }
            if (now == null) {
                dao.deleteTaste(serverId, songId)
            } else {
                dao.putTaste(TasteRow(serverId, songId, key, now.name, clock()))
            }
            if (serverId != TasteBook.PHONE && server.takesChanges(serverId)) {
                outbox.enqueue(
                    NewOp(serverId, OpKind.TASTE, songId, songId, now?.name.orEmpty())
                )
            }
        }
    }

    /** Where the mark of [track] is kept: with the server's copy, if one is known. */
    private fun homeOf(track: Track, key: String): Pair<Int, String> {
        val here = TasteBook.placeOf(track)
        if (here.first != TasteBook.PHONE) {
            return if (server.takesChanges(here.first)) here else TasteBook.PHONE to track.id
        }
        val servers = dao.sdLinksByPaths(listOf(here.second)).flatMap { dao.linksOf(it.trackKey) }
            .filter { it.sourceKind == TrackLinkRow.SERVER }
            .mapNotNull { link -> link.sourceId.toIntOrNull()?.let { it to link.sourceTrackId } }
            .filter { server.takesChanges(it.first) }
        val active = server.active()
        return servers.firstOrNull { it.first == active }
            ?: servers.firstOrNull()
            ?: dao.tasteOf(key)
                .firstOrNull { TasteBook.isOther(it, track) && server.takesChanges(it.serverId) }
                ?.let { it.serverId to it.songId }
            ?: here
    }

    /** The marks as the server has them right now, as far as it answers. Blocks like [refresh]. */
    fun fresh(): TasteBook {
        refresh()
        return TasteBook(dao.allTaste())
    }

    /**
     * Reads both lists of the server in use again. What cannot be read stays as it was. Blocks;
     * call it off the main thread.
     */
    @Suppress("TooGenericExceptionCaught") // the marks known so far do as well
    fun refresh() {
        val serverId = server.active() ?: return
        try {
            val before = waiting(serverId)
            val service = server.service(serverId)
            val lists = service.getTasteLists()
            val read = Mark.entries.associateWith { songsOf(service, lists, it) }
            store(serverId, read, before)
        } catch (e: Exception) {
            // Class name only: messages of network errors can carry the server's host name.
            Timber.i("Likes not read: %s", e.javaClass.simpleName)
        }
    }

    @Suppress("TooGenericExceptionCaught")
    private fun songsOf(service: MusicService, lists: List<Playlist>, mark: Mark) = try {
        lists.filter { it.name == mark.listName }.flatMap { service.getTasteSongs(it.id) }
    } catch (e: Exception) {
        Timber.i("%s not read: %s", mark, e.javaClass.simpleName)
        null
    }

    @Synchronized
    private fun store(serverId: Int, read: Map<Mark, List<Track>?>, waitingBefore: Set<String>) {
        // A song in both lists is disliked: that one is written last.
        val fresh = LinkedHashMap<String, TasteRow>()
        val known = dao.tasteOfServer(serverId)
        Mark.entries.forEach { mark ->
            val rows = read[mark]?.map {
                TasteRow(serverId, it.id, SongMix.keyOf(it), mark.name, clock())
            } ?: known.filter { it.mark == mark }
            rows.forEach { fresh[it.songId] = it }
        }
        // The server has yet to hear of these.
        val waiting = waitingBefore + waiting(serverId)
        waiting.forEach(fresh::remove)
        known.filter { it.songId in waiting }.forEach { fresh[it.songId] = it }
        dao.replaceTaste(serverId, fresh.values.toList())
    }

    private fun waiting(serverId: Int): Set<String> = dao.allOps()
        .filter { it.serverId == serverId && it.kind == OpKind.TASTE.name }
        .mapTo(HashSet()) { it.targetKey }

    companion object {
        /**
         * Makes the lists of a server say [mark] about a song. The old mark goes first, so that a
         * failure leaves none. A list is only ever changed by this one song.
         */
        fun send(service: MusicService, songId: String, mark: Mark?) {
            val lists = service.getTasteLists()
            Mark.entries.filter { it != mark }.forEach { old ->
                lists.filter { it.name == old.listName }.forEach { list ->
                    val songs = service.getTasteSongs(list.id)
                    songs.indices.filter { songs[it].id == songId }.asReversed()
                        .forEach { service.removeSongFromPlaylist(list.id, it) }
                }
            }
            if (mark == null) return
            val mine = lists.filter { it.name == mark.listName }.minByOrNull { it.id }
            when {
                mine == null ->
                    service.createPlaylist(null, mark.listName, listOf(Track(id = songId)))

                service.getTasteSongs(mine.id).none { it.id == songId } ->
                    service.addSongToPlaylist(mine.id, songId)
            }
        }
    }
}
