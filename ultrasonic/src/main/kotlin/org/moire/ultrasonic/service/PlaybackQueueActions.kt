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
    private val toItem: (Track) -> MediaItem = { it.toMediaItem() }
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
        val inOrder = !shuffle && !shuffleWasEnabled
        val playsNow = autoPlay && insertionMode == QueueInsertionMode.CLEAR && inOrder
        if (playsNow && isLongFrom(tracks, startIndex)) {
            return playFrom(tracks, startIndex, startPositionMs)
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
    private suspend fun playFrom(tracks: List<Track>, start: Int, positionMs: Long) {
        val end = minOf(start + AT_ONCE, tracks.size)
        playback.setMediaItems(tracks.subList(start, end).toItems(), 0, positionMs)
        playback.prepare()
        playback.play()
        rest = scope.launch {
            withTimeoutOrNull(START_MS) { playback.snapshot.first { it.isPlaying } }
            val after = tracks.drop(end).toItems()
            val before = tracks.take(start).toItems()
            // Not into a queue that was emptied or replaced meanwhile.
            if (isQueued(tracks[start])) playback.addMediaItems(after)
            if (isQueued(tracks[start])) playback.addMediaItems(0, before)
        }
    }

    private fun isLongFrom(tracks: List<Track>, start: Int) =
        start in tracks.indices && tracks.size > AT_ONCE

    private fun isQueued(track: Track) =
        playback.snapshot.value.queueInPlayOrder.any { it.mediaItem.mediaId == track.id }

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
