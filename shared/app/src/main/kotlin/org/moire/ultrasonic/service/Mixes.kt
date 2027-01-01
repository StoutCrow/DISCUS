/*
 * Mixes.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import java.util.concurrent.TimeUnit
import kotlin.random.Random
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.PlayCount
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.domain.Track

/** Queues made from the user's own ratings and plays. */
enum class Mix(@StringRes val title: Int, @DrawableRes val icon: Int, @StringRes val empty: Int) {
    FAVOURITES(R.string.mix_favourites, R.drawable.rating_star_full, R.string.mix_favourites_empty),
    ON_REPEAT(R.string.mix_on_repeat, R.drawable.media_repeat_all, R.string.mix_on_repeat_empty),
    REDISCOVER(R.string.mix_rediscover, R.drawable.ic_history, R.string.mix_rediscover_empty),
    NEVER_PLAYED(R.string.mix_never_played, R.drawable.ic_library, R.string.mix_never_played_empty);

    companion object {
        fun named(name: String?) = entries.find { it.name == name }
    }
}

/** The rules of the mixes. [ever] and [lately] are the plays on this phone, by [trackKey]. */
class MixRules(
    private val now: Long,
    private val ever: Map<String, PlayCount>,
    private val lately: Map<String, PlayCount>
) {
    private class Song(val track: Track, val plays: Int, val last: Long, val lately: Int) {
        val liked = track.starred || (track.userRating ?: 0) >= LIKED
    }

    fun pick(mix: Mix, songs: List<Track>, rng: Random, size: Int = SIZE): List<Track> {
        val all = songs.distinctBy(::trackKey).map(::read)
        val longAgo = now - TimeUnit.DAYS.toMillis(LONG_DAYS)
        val picked = when (mix) {
            Mix.FAVOURITES -> all.filter { it.liked }.shuffled(rng)

            Mix.ON_REPEAT -> all.filter { it.lately >= OFTEN_LATELY }
                .sortedByDescending { it.lately }

            Mix.REDISCOVER -> all.filter {
                (it.liked || it.plays >= OFTEN) && it.plays > 0 && it.last < longAgo
            }.shuffled(rng)

            Mix.NEVER_PLAYED -> all.filter { it.plays == 0 && it.last == 0L }.shuffled(rng)
        }
        return picked.take(size).map { it.track }
    }

    /** The songs to have at hand: played a lot lately, then liked, then played often. */
    fun worthKeeping(songs: List<Track>, isHere: (Track) -> Boolean): List<Track> {
        val rank = compareBy<Song> {
            when {
                it.lately >= OFTEN_LATELY -> 0
                it.liked -> 1
                else -> 2
            }
        }
        // Among equals those that are here stay, so that nothing is fetched back and forth.
        return songs.distinctBy(::trackKey).map(::read)
            .filter { it.lately >= OFTEN_LATELY || it.liked || it.plays >= OFTEN }
            .sortedWith(
                rank.thenByDescending { isHere(it.track) }
                    .thenByDescending { it.lately }.thenByDescending { it.plays }
            )
            .map { it.track }
    }

    /** The server knows the plays of every device, this phone also those it was not told of. */
    private fun read(track: Track): Song {
        val here = ever[trackKey(track)]
        return Song(
            track,
            maxOf(track.playCount ?: 0, here?.plays ?: 0),
            maxOf(track.lastPlayed?.time ?: 0, here?.lastAt ?: 0),
            lately[trackKey(track)]?.plays ?: 0
        )
    }

    companion object {
        const val SIZE = 50
        const val LATELY_DAYS = 30L
        private const val LONG_DAYS = 60L
        private const val LIKED = 4
        private const val OFTEN = 3
        private const val OFTEN_LATELY = 2
    }
}

class Mixes(
    private val allSongs: AllSongs,
    private val dao: OverlayDao,
    private val taste: () -> TasteBook = { TasteBook() }
) {
    /** The same all day, unless a [fresh] one is wanted. Blocks; call it off the main thread. */
    fun load(mix: Mix, fresh: Boolean): List<Track> {
        val now = System.currentTimeMillis()
        val rng = if (fresh) Random.Default else Random(TimeUnit.MILLISECONDS.toDays(now))
        return rules(now).pick(mix, taste().wanted(allSongs.load()), rng)
    }

    /** All songs, and the best of them to have on the phone. Blocks like [load]. */
    fun worthKeeping(isHere: (Track) -> Boolean): Pair<List<Track>, List<Track>> {
        val songs = allSongs.load()
        return songs to
            rules(System.currentTimeMillis()).worthKeeping(taste().wanted(songs), isHere)
    }

    private fun rules(now: Long) =
        MixRules(now, counts(0), counts(now - TimeUnit.DAYS.toMillis(MixRules.LATELY_DAYS)))

    private fun counts(since: Long) = dao.playCounts(since).associateBy { it.trackKey }
}
