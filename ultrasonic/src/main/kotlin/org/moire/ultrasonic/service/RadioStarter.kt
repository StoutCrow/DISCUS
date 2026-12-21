/*
 * RadioStarter.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import kotlin.random.Random
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.data.toTrack
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.UiUtil.toast
import timber.log.Timber

/** Pure queue rules of a radio: seed first, similar, top, local mixed in, random fill. */
object RadioBuilder {
    const val SIZE = 50
    private const val LOCAL_EVERY = 4

    fun build(
        seed: Track?,
        similar: List<Track>,
        top: List<Track>,
        local: List<Track>,
        random: List<Track>,
        size: Int = SIZE,
        rng: Random = Random.Default
    ): List<Track> {
        val seen = HashSet<String>()
        fun List<Track>.fresh() = filter { seen.add(trackKey(it)) }

        val ordered = ArrayList<Track>()
        seed?.let { if (seen.add(trackKey(it))) ordered += it }
        ordered += similar.fresh()
        ordered += top.fresh().shuffled(rng)
        // One local song after every few server songs, as far as the local pool lasts.
        val localPool = local.fresh().shuffled(rng).take(size / LOCAL_EVERY)
        val mixed = ArrayList<Track>()
        var nextLocal = 0
        ordered.forEachIndexed { i, track ->
            mixed += track
            if ((i + 1) % (LOCAL_EVERY - 1) == 0 && nextLocal < localPool.size) {
                mixed += localPool[nextLocal++]
            }
        }
        while (nextLocal < localPool.size) mixed += localPool[nextLocal++]
        val fill = random.fresh().shuffled(rng)
        return (mixed + fill).take(size)
    }
}

/**
 * "Start radio" (from a song or an artist) and "Shuffle all": builds a queue from the
 * server's similar songs and top songs, local songs mixed in, random songs as the fill,
 * and plays it. The server is optional: offline, local songs alone make the queue.
 */
@Suppress("TooGenericExceptionCaught") // each source is optional
class RadioStarter(
    private val musicServiceFactory: MusicServiceFactory,
    private val dao: SdCardLibraryDao,
    private val unifiedLibrary: UnifiedLibraryRepository,
    private val queue: PlaybackQueueActions
) {
    fun startFor(fragment: Fragment, seed: Track) = run(fragment) { forSong(seed) }

    fun startForArtist(fragment: Fragment, artistId: String?, name: String?) =
        run(fragment) { forArtist(artistId, name) }

    fun shuffleAll(fragment: Fragment) = run(fragment) { everything() }

    private fun run(fragment: Fragment, build: () -> List<Track>) {
        fragment.lifecycleScope.launch {
            val tracks = withContext(Dispatchers.IO) { build() }
            if (tracks.isEmpty()) {
                toast(fragment.getString(R.string.radio_failed), fragment.context)
                return@launch
            }
            queue.add(tracks, QueueInsertionMode.CLEAR, autoPlay = true)
        }
    }

    internal fun forSong(seed: Track): List<Track> {
        val onServer = !isSdTrackId(seed.id)
        val similar = if (onServer) {
            attempt { service().getSimilarSongs(seed.id, RadioBuilder.SIZE) }.orEmpty()
        } else {
            emptyList()
        }
        val top = seed.artist?.takeIf { onServer }
            ?.let { artist -> attempt { service().getTopSongs(artist, TOP_COUNT) } }.orEmpty()
        return RadioBuilder.build(seed, similar, top, localOf(seed.artist), randomFill())
    }

    internal fun forArtist(artistId: String?, name: String?): List<Track> {
        val similar = artistId?.takeIf { !it.startsWith("local-") }
            ?.let { id -> attempt { service().getSimilarSongs(id, RadioBuilder.SIZE) } }.orEmpty()
        val top = name?.let { n -> attempt { service().getTopSongs(n, TOP_COUNT) } }.orEmpty()
        return RadioBuilder.build(null, similar, top, localOf(name), randomFill())
    }

    internal fun everything(): List<Track> = RadioBuilder.build(
        null,
        emptyList(),
        emptyList(),
        emptyList(),
        randomFill(SHUFFLE_ALL_SIZE),
        SHUFFLE_ALL_SIZE
    )

    private fun service() = musicServiceFactory.getMusicService()

    private fun localOf(artist: String?): List<Track> = try {
        val own = artist?.let {
            dao.randomTracksOfArtist(sortKey(it), RadioBuilder.SIZE).map { e -> e.toTrack() }
        }.orEmpty()
        own + dao.randomTracks(RadioBuilder.SIZE / 2).map { it.toTrack() }
    } catch (e: Exception) {
        Timber.w(e, "No local songs for the radio")
        emptyList()
    }

    private fun randomFill(size: Int = RadioBuilder.SIZE): List<Track> {
        val server = attempt { service().getRandomSongs(size).getChildren() }
            .orEmpty().filterIsInstance<Track>()
        // Same merge as the Random tab: server and local, deduped.
        return unifiedLibrary.withSdRandom(server, size).filterIsInstance<Track>()
    }

    private fun <T> attempt(block: () -> T): T? = try {
        block()
    } catch (e: Exception) {
        Timber.i(e, "Radio source failed")
        null
    }

    private companion object {
        const val TOP_COUNT = 20
        const val SHUFFLE_ALL_SIZE = 200
    }
}
