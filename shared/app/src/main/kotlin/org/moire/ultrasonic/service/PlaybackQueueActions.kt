package org.moire.ultrasonic.service

import androidx.media3.common.C
import androidx.media3.common.MediaItem
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.toMediaItem
import timber.log.Timber

enum class QueueInsertionMode { CLEAR, APPEND, AFTER_CURRENT }

/** Higher-level queue operations shared by track-list ViewModels during the UI migration. */
class PlaybackQueueActions(
    private val playback: PlaybackRepository,
    // Outlives the screen that started it: the rest of a queue still arrives after leaving it.
    private val scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.Main),
    private val toItem: (Track) -> MediaItem = { it.toMediaItem() },
    private val taste: () -> TasteBook = { TasteBook() }
) {
    private var rest: Job? = null

    suspend fun add(
        tracks: List<Track>,
        insertionMode: QueueInsertionMode,
        autoPlay: Boolean,
        shuffle: Boolean = false,
        startIndex: Int = C.INDEX_UNSET,
        startPositionMs: Long = 0
    ) {
        Timber.i(
            "Playback queue requested: tracks=%d, mode=%s, autoplay=%s, shuffle=%s",
            tracks.size,
            insertionMode,
            autoPlay,
            shuffle
        )
        settleRest(replaced = insertionMode == QueueInsertionMode.CLEAR)
        val shuffleWasEnabled = playback.snapshot.value.shuffleModeEnabled
        val shuffles = shuffle || shuffleWasEnabled
        if (autoPlay && insertionMode == QueueInsertionMode.CLEAR && tracks.size > AT_ONCE) {
            return playFrom(tracks, startIndex, startPositionMs, shuffles)
        }
        val items = tracks.toItems()
        when (insertionMode) {
            QueueInsertionMode.CLEAR -> playback.setMediaItems(items, startIndex, startPositionMs)

            QueueInsertionMode.APPEND -> playback.addMediaItems(items)

            QueueInsertionMode.AFTER_CURRENT -> {
                val insertAt = (playback.snapshot.value.currentMediaItemIndex + 1)
                    .coerceIn(0, playback.snapshot.value.queueInPlayOrder.size)
                playback.addMediaItems(insertAt, items)
            }
        }
        if (shuffle || (shuffleWasEnabled && insertionMode == QueueInsertionMode.CLEAR)) {
            val shuffleFromStart = insertionMode == QueueInsertionMode.CLEAR &&
                startIndex == C.INDEX_UNSET
            playback.setShuffleModeEnabled(true, fromStart = shuffleFromStart)
        }
        playback.prepare()
        if (autoPlay) playback.play()
    }

    /**
     * Plays the chosen song without waiting for the rest of a long list. The songs around it are
     * added once it sounds.
     */
    private suspend fun playFrom(
        tracks: List<Track>,
        startIndex: Int,
        positionMs: Long,
        shuffles: Boolean
    ) {
        val chosen = when {
            startIndex in tracks.indices -> startIndex
            shuffles -> taste().first(tracks)
            else -> 0
        }
        // Shuffled, all other songs come after the chosen one: only what follows is mixed.
        val list = if (shuffles) {
            listOf(tracks[chosen]) + tracks.filterIndexed { i, _ -> i != chosen }
        } else {
            tracks
        }
        val start = if (shuffles) 0 else chosen
        val end = minOf(start + AT_ONCE, list.size)
        playback.setMediaItems(list.subList(start, end).toItems(), 0, positionMs)
        if (shuffles) playback.setShuffleModeEnabled(true, fromStart = false)
        playback.prepare()
        playback.play()
        rest = scope.launch {
            withTimeoutOrNull(START_MS) { playback.snapshot.first { it.isPlaying } }
            val after = list.drop(end).toItems()
            val before = list.take(start).toItems()
            // Not into a queue that was emptied or replaced meanwhile.
            if (isQueued(list[start])) playback.addMediaItems(after)
            if (before.isNotEmpty() && isQueued(list[start])) playback.addMediaItems(0, before)
            // Mixed again, now with everything in it, unless it was turned off meanwhile.
            if (shuffles && playback.snapshot.value.shuffleModeEnabled) {
                playback.setShuffleModeEnabled(true, fromStart = false)
            }
        }
    }
    private fun isQueued(track: Track) =
        playback.snapshot.value.queueInPlayOrder.any { it.mediaItem.mediaId == track.id }

    /** Waits until a queue that is still being filled is complete. */
    suspend fun settle() = settleRest(replaced = false)

    /** A queue that is still being filled is completed first, or left if it gets [replaced]. */
    private suspend fun settleRest(replaced: Boolean) {
        if (replaced) rest?.cancelAndJoin() else rest?.join()
        rest = null
    }

    // Each song asks the disk: a long list would hold the screen still.
    private suspend fun List<Track>.toItems() = withContext(Dispatchers.IO) { map(toItem) }

    suspend fun playAppended(track: Track, replaceQueue: Boolean) {
        settleRest(replaced = replaceQueue)
        val startIndex = if (replaceQueue) 0 else playback.snapshot.value.queueInPlayOrder.size
        if (replaceQueue) {
            playback.setMediaItems(listOf(track.toMediaItem()), 0, 0)
        } else {
            playback.addMediaItems(listOf(track.toMediaItem()))
        }
        playback.seekTo(startIndex, 0)
        playback.prepare()
        playback.play()
    }

    private companion object {
        /** The chosen song and the next few, so that skipping works from the start. */
        const val AT_ONCE = 5
        const val START_MS = 5_000L
    }
}
