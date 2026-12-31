/*
 * TvSongMenu.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import androidx.lifecycle.lifecycleScope
import androidx.media3.common.HeartRating
import androidx.media3.common.StarRating
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.audiofx.SoundOutput
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.PlaybackSpeedDialog
import org.moire.ultrasonic.fragment.SleepTimerDialog
import org.moire.ultrasonic.lyrics.LyricsDelay
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.service.DownloadState
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.service.SleepTimer
import org.moire.ultrasonic.service.SongMixer
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.view.TasteButtons

/** What can be done with [song]: held OK, the Menu key, or "More" on the player. */
fun TvScreen.songMenu(
    song: Track,
    playing: Boolean = false,
    lyrics: (() -> LyricsDoc)? = null,
    changed: () -> Unit = {}
) {
    val actions = ArrayList<Pair<String, () -> Unit>>()
    fun add(label: Int, act: () -> Unit) = actions.add(text(label) to act)

    add(R.string.tv_play_next) { queueSong(song, QueueInsertionMode.AFTER_CURRENT) }
    add(R.string.tv_add_to_queue) { queueSong(song, QueueInsertionMode.APPEND) }
    add(R.string.mix_start) { startMix(song) }
    if (playing && host.mixer.isMix) {
        add(R.string.mix_more) { adjustMix(song, more = true) }
        add(R.string.mix_less) { adjustMix(song, more = false) }
    }
    if (!host.activeServer.isOffline()) {
        add(if (song.starred) R.string.sheet_no_heart else R.string.sheet_heart) {
            toggleHeart(song)
            changed()
        }
    }
    if (!host.activeServer.isOffline()) {
        val stars = song.userRating ?: 0
        val said = if (stars > 0) "\u2605".repeat(stars) else text(R.string.tv_rate_none)
        actions += host.getString(R.string.tv_rate, said) to { rate(song, changed) }
        add(R.string.tv_add_to_playlist) { choosePlaylist(listOf(song)) }
    }
    // A song with a heart has neither like nor dislike.
    if (!song.starred) {
        val now = host.taste.book.value.of(song)
        Mark.entries.forEach { mark ->
            add(TasteButtons.label(mark, now)) { toggleMark(song, mark) }
        }
    }
    when (host.downloads.getDownloadState(song)) {
        DownloadState.DONE, DownloadState.PINNED -> add(R.string.tv_delete_download) {
            deleteDownload(song)
        }

        DownloadState.QUEUED, DownloadState.DOWNLOADING, DownloadState.RETRYING ->
            add(R.string.downloads_stop) { host.downloads.cancel(song) }

        else -> add(R.string.tv_download) { download(listOf(song)) }
    }

    if (playing) {
        val sleep = SleepTimerDialog.label(host, SleepTimer.shared.state.value)
        actions += (sleep ?: text(R.string.sleep_title)) to { SleepTimerDialog.show(host) }
        val speed = host.playback.snapshot.value.speed
        actions += host.getString(
            R.string.speed_menu,
            PlaybackSpeedDialog.label(host, speed)
        ) to {
            PlaybackSpeedDialog.show(host, speed) {
                host.lifecycleScope.launch { host.playback.setSpeed(it) }
            }
        }
        add(R.string.lyrics_delay_title) { lyricsTiming() }
        lyrics?.let { add(R.string.tv_practice) { practice(it) } }
    }

    menu(song.title, actions)
}

/** Five stars, or none again. */
private fun TvScreen.rate(song: Track, changed: () -> Unit) = menu(
    song.title,
    (MOST_STARS downTo 0).map { stars ->
        (if (stars == 0) text(R.string.tv_rate_none) else "\u2605".repeat(stars)) to {
            song.userRating = stars
            host.ratings.submitRating(
                RatingUpdate(song.id, StarRating(MOST_STARS, stars.toFloat()), track = song)
            )
            changed()
        }
    }
)

private const val MOST_STARS = 5
private const val TIMING_STEPS = 10

/** How much later the words come, for where the sound comes out now. */
fun TvScreen.lyricsTiming(done: () -> Unit = {}) {
    val output = SoundOutput.current(host)
    val choices = (-TIMING_STEPS..TIMING_STEPS).map { it * LyricsDelay.MOST_MS / TIMING_STEPS / 2 }
    val now = LyricsDelay.of(output)
    MaterialAlertDialogBuilder(host)
        .setTitle(R.string.lyrics_delay_title)
        .setSingleChoiceItems(
            choices.map { LyricsDelay.text(host, it) }.toTypedArray(),
            choices.indexOf(now)
        ) { dialog, which ->
            LyricsDelay.set(output, choices[which])
            done()
            dialog.dismiss()
        }
        .show()
}

private fun TvScreen.adjustMix(song: Track, more: Boolean) {
    host.lifecycleScope.launch {
        val changed = host.mixer.adjust(song, more)
        val said = if (more) R.string.mix_closer else R.string.mix_away
        host.toast(host.getString(if (changed) said else R.string.mix_same, song.title.orEmpty()))
    }
}

private fun TvScreen.queueSong(song: Track, mode: QueueInsertionMode) =
    queueSongs(listOf(song), mode)

fun TvScreen.queueSongs(songs: List<Track>, mode: QueueInsertionMode) {
    if (songs.isEmpty()) return say(R.string.tv_nothing_to_play)
    host.lifecycleScope.launch {
        host.queue.add(songs, mode, autoPlay = false)
        say(R.string.tv_queued)
    }
}

private fun TvScreen.startMix(song: Track) {
    // The activity's scope: the mix must start even when this screen is left.
    host.lifecycleScope.launch {
        val name = song.title.orEmpty()
        val said = when (host.mixer.start(listOf(song), replayed = true)) {
            SongMixer.Outcome.STARTED -> host.getString(R.string.mix_from, name)
            SongMixer.Outcome.FILLED -> host.getString(R.string.mix_filled, name)
            SongMixer.Outcome.EMPTY -> host.getString(R.string.radio_failed)
        }
        host.toast(said)
    }
}

/** The server's favorite; the like or dislike beside it goes with it. */
fun toggleHeart(song: Track) {
    song.starred = !song.starred
    UltrasonicBus.publishRatingSubmitted(
        RatingUpdate(song.id, HeartRating(song.starred), track = song)
    )
}

fun TvScreen.toggleMark(song: Track, mark: Mark) {
    host.lifecycleScope.launch(Dispatchers.IO) { host.taste.toggle(song, mark) }
}

/** Kept until deleted, as a pinned song is on the phone. */
fun TvScreen.download(songs: List<Track>) {
    if (songs.isEmpty()) return say(R.string.tv_nothing_to_play)
    host.lifecycleScope.launch {
        withContext(Dispatchers.IO) { host.smart.onKeptByHand(songs) }
        host.downloads.downloadAsync(songs, save = true, updateSaveFlag = true)
        host.toast(
            host.resources.getQuantityString(
                R.plurals.n_songs_to_be_downloaded,
                songs.size,
                songs.size
            )
        )
    }
}

fun TvScreen.deleteDownload(song: Track) {
    host.lifecycleScope.launch {
        withContext(Dispatchers.IO) { host.smart.onDeletedByHand(listOf(song)) }
        host.downloads.deleteAsync(listOf(song))
    }
}
