/*
 * SongMixer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.MediaItem
import kotlin.random.Random
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.toMediaItem
import org.moire.ultrasonic.util.toTrack
import timber.log.Timber

/** Plays mixes of songs like some others, and picks the rest again when told more or less. */
class SongMixer(
    private val playback: PlaybackRepository,
    private val queue: PlaybackQueueActions,
    private val radio: RadioStarter,
    private val sources: Sources,
    private val items: Items = Items({ it.toMediaItem() }, { it.toTrack() })
) {
    class Items(val from: (Track) -> MediaItem, val track: (MediaItem) -> Track)

    /** All of these block. */
    class Sources(
        val songs: () -> List<Track>,
        val similar: (Track) -> List<Track>,
        val dao: OverlayDao,
        val taste: () -> TasteBook = { TasteBook() }
    )

    /** [FILLED]: hardly anything is like it, so other songs play too. */
    enum class Outcome { STARTED, FILLED, EMPTY }

    private class Mix(val seeds: List<Track>, val songs: List<Track>, val similar: Set<String>) {
        val liked = ArrayList<Track>()
        val disliked = ArrayList<Track>()
    }

    private var mix: Mix? = null

    /** The ids of the songs that a mix put in the queue. */
    private var placed = emptySet<String>()
    private val working = Mutex()

    private var reasons = emptyMap<String, List<MixReason>>()

    /** Why the mix that plays has the song [id]; nothing for one that no mix picked. */
    fun why(id: String): List<MixReason> = reasons[id]?.takeIf { id in placed && isMix }.orEmpty()

    /** Whether the queue is still a mix that can be changed. */
    val isMix: Boolean
        get() = mix != null && placed.isNotEmpty() &&
            playback.snapshot.value.queueInPlayOrder
                .count { it.mediaItem.mediaId in placed } >= minOf(placed.size, STILL_MIX)

    /**
     * Plays a mix from [seeds]. The first song of [replayed] seeds plays before it; other seeds,
     * such as those of an album, are left out.
     */
    suspend fun start(seeds: List<Track>, replayed: Boolean): Outcome = working.withLock {
        val first = seeds.randomOrNull() ?: return Outcome.EMPTY
        val made = withContext(Dispatchers.IO) {
            val similar = sources.similar(first)
            Mix(seeds, sources.songs() + similar, similar.mapTo(HashSet(), SongMix::keyOf))
        }
        val out = (if (replayed) listOf(first) else seeds).mapTo(HashSet(), SongMix::keyOf)
        val picks = choose(made, out, SongMix.SIZE - 1)
        val songs = picks.ifEmpty {
            withContext(Dispatchers.IO) { radio.forSong(first) }
                .filter { SongMix.keyOf(it) != SongMix.keyOf(first) }
        }
        // Known before the queue shows them.
        if (picks.isEmpty()) reasons = emptyMap()
        mix = made
        placed = songs.mapTo(HashSet()) { it.id }
        play(first, songs)
        if (picks.isEmpty()) Outcome.FILLED else Outcome.STARTED
    }

    /**
     * Picks what is left of the mix again, closer to [song] or away from it. False when too few
     * songs fit: then the others stay.
     */
    suspend fun adjust(song: Track, more: Boolean): Boolean = working.withLock {
        val now = mix ?: return false
        queue.settle()
        (if (more) now.liked else now.disliked) += song
        val state = playback.snapshot.value
        val upcoming = state.queueInPlayOrder.drop(state.currentPlayOrderIndex + 1)
        val drop = upcoming.map { it.mediaItem.mediaId }.filterTo(HashSet()) { it in placed }
        val stay = state.queueInPlayOrder.filter { it.mediaItem.mediaId !in drop }
            .mapTo(HashSet()) { SongMix.keyOf(items.track(it.mediaItem)) }
        val found = choose(now, stay, maxOf(LEAST, drop.size))
        val enough = found.size >= minOf(LEAST, drop.size)
        val picks = if (enough) found else emptyList()
        if (!enough) drop.clear()
        if (!more) drop += song.id
        placed = placed + picks.map { it.id }
        replaceUpcoming(picks) { it in drop }
        placed = placed - drop + picks.map { it.id }
        val skips = !more && playback.snapshot.value.currentMediaItem?.mediaId == song.id
        if (skips) playback.seekToNext()
        enough
    }

    private suspend fun choose(from: Mix, out: Set<String>, count: Int) =
        withContext(Dispatchers.Default) {
            val taste = withContext(Dispatchers.IO) { sources.taste() }
            // The songs it is to be like count alone: they pull harder than one among many.
            val wish = MixWish(
                from.liked.ifEmpty { from.seeds },
                from.disliked,
                out,
                from.similar,
                withContext(Dispatchers.IO) {
                    MixHistory(sources.dao.allPlays(), System.currentTimeMillis())
                },
                count,
                taste.liked()
            )
            val made = SongMix(wish, taste.wanted(from.songs), Random.Default)
            made.pick().also { reasons = reasons + made.reasons }
        }

    private suspend fun play(first: Track, songs: List<Track>) {
        val state = playback.snapshot.value
        val current = state.currentMediaItem?.let(items.track)
        val isOn = state.isPlaying && current != null &&
            SongMix.keyOf(current) == SongMix.keyOf(first)
        val behind = state.queueInPlayOrder.size - state.currentPlayOrderIndex
        if (isOn && behind < MANY) {
            // It plays on without a gap.
            queue.settle()
            replaceUpcoming(songs) { true }
        } else {
            queue.add(listOf(first) + songs, QueueInsertionMode.CLEAR, autoPlay = true)
        }
    }

    private suspend fun replaceUpcoming(songs: List<Track>, drop: (String) -> Boolean) {
        val new = withContext(Dispatchers.IO) { songs.map(items.from) }
        val state = playback.snapshot.value
        val gone = state.queueInPlayOrder.drop(state.currentPlayOrderIndex + 1)
            .filter { drop(it.mediaItem.mediaId) }.map { it.mediaItemIndex }
        Timber.i("Mix: %d songs out, %d in", gone.size, new.size)
        // The new ones first, so that the queue never runs out meanwhile.
        playback.addMediaItems(new)
        gone.sortedDescending().forEach { playback.removeMediaItem(it) }
    }

    companion object {
        private const val STILL_MIX = 3
        private const val LEAST = 10
        private const val MANY = 200

        /** The server's own idea of what is like a song; nothing for songs it does not know. */
        @Suppress("TooGenericExceptionCaught") // a mix also works without it
        fun similarOnServer(services: MusicServiceFactory, track: Track): List<Track> = try {
            if (isSdTrackId(track.id)) {
                emptyList()
            } else {
                services.getMusicService().getSimilarSongs(track.id, SongMix.SIZE)
            }
        } catch (e: Exception) {
            Timber.i(e, "No similar songs from the server")
            emptyList()
        }
    }
}
