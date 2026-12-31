/*
 * StageHost.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Color
import android.util.AttributeSet
import android.util.Size
import android.view.View
import android.widget.FrameLayout
import androidx.core.view.isInvisible
import kotlin.math.min
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.lyrics.LyricsDelay
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.PlaybackSnapshot
import org.moire.ultrasonic.service.TapeDeck
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.RichMotion
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.util.toTrack
import timber.log.Timber

/** Tells a [StageView] what plays, until it is cancelled. */
class StageFeed(
    private val playback: PlaybackRepository,
    private val images: ImageLoaderProvider,
    private val lyrics: LyricsLoader
) {
    suspend fun follow(stage: StageView) = coroutineScope {
        stage.display.showClock = StageSettings.clock
        launch { RichMotion.light.collect(stage::setMoving) }
        launch {
            playback.snapshot.distinctUntilChanged { old, new ->
                old.currentMediaItem?.mediaId == new.currentMediaItem?.mediaId &&
                    old.currentPlayOrderIndex == new.currentPlayOrderIndex &&
                    old.queueInPlayOrder.size == new.queueInPlayOrder.size
            }.collectLatest {
                val queue = it.queueInPlayOrder.map { item -> item.mediaItem.mediaId }
                val place = it.currentPlayOrderIndex
                // Songs that were put behind the tape are not on it.
                val tape = TapeDeck.inside(queue)?.takeIf { made -> place in made.songs.indices }
                stage.setTape(tape?.to(place))
                stage.setInfo(info(stage, it))
            }
        }
        launch {
            playback.snapshot.map { it.currentMediaItem }
                .distinctUntilChanged { old, new -> old?.mediaId == new?.mediaId }
                .collectLatest { showSong(stage, it?.toTrack()) }
        }
        followProgress(stage)
    }

    private fun info(stage: StageView, now: PlaybackSnapshot): StageInfo {
        val words = stage.resources
        val track = now.currentMediaItem?.toTrack()
            ?: return StageInfo(title = words.getString(R.string.car_no_song))
        val queue = now.queueInPlayOrder
        val at = now.currentPlayOrderIndex
        val next = queue.getOrNull(at + 1)?.mediaItem?.mediaMetadata?.title
        val details = StageSettings.details
        val speed = track.bitRate?.takeIf { it > 0 }
            ?.let { words.getString(R.string.song_details_kbps, it) }
        return StageInfo(
            title = track.title.orEmpty(),
            artist = SongText.artists(track.artist),
            album = if (details) SongText.line(track.album, SongText.year(track.year)) else "",
            quality = if (StageSettings.quality) {
                listOfNotNull(track.suffix?.uppercase(), speed).joinToString(" ")
            } else {
                ""
            },
            next = if (next != null && StageSettings.upNext) {
                words.getString(R.string.stage_up_next, next)
            } else {
                ""
            },
            place = if (details && at >= 0) {
                words.getString(R.string.player_queue_place, at + 1, queue.size)
            } else {
                ""
            }
        )
    }

    private suspend fun showSong(stage: StageView, track: Track?) = coroutineScope {
        stage.display.words = LyricsDoc.EMPTY
        launch { stage.setCover(track?.let { load(it) }) }
        if (track == null || stage.wish.brief || !StageSettings.lyrics) return@coroutineScope
        // Only lyrics that follow the song: the others would say nothing about where it is.
        lyrics.load(track).takeIf { it.synced }?.let { stage.display.words = it }
    }

    private suspend fun load(track: Track): Bitmap? = runCatching {
        images.getImageLoader().getImage(track, large = true, COVER_PX).await()
    }.onFailure {
        if (it is CancellationException) throw it
        Timber.i(it, "No cover for the player")
    }.getOrNull()

    private suspend fun followProgress(stage: StageView) {
        playback.snapshot
            .map { Triple(it.isPlaying, it.speed, it.currentMediaItem?.mediaId) }
            .distinctUntilChanged()
            .collectLatest { (playing, speed) ->
                stage.setPlaying(playing)
                while (true) {
                    val now = playback.readProgress()
                    stage.at(now.currentPositionMs, now.durationMs, speed)
                    delay(untilNextLine(stage, LyricsDelay.heard(now.currentPositionMs)))
                }
            }
    }

    private fun untilNextLine(stage: StageView, positionMs: Long): Long {
        val words = stage.display.words
        val next = words.lines.getOrNull(words.lineIndexAt(positionMs) + 1)
        return ((next?.timeMs ?: Long.MAX_VALUE) - positionMs).coerceIn(SOON_MS, CHECK_MS)
    }

    private companion object {
        const val COVER_PX = 720
        const val CHECK_MS = 1_000L
        const val SOON_MS = 100L
    }
}

/** The place of the [StageView]: builds it for what is wished and for the size it has. */
class StageHost(context: Context, attrs: AttributeSet? = null) : FrameLayout(context, attrs) {
    private val room = MutableStateFlow(Size(0, 0))
    private val wished = MutableStateFlow<StageWish?>(null)

    /** Null: nothing, and what lies under it is seen. */
    var wish: StageWish? by wished::value

    var stage: StageView? = null
        private set

    /** Hears when a stage is there, or null when it goes. */
    var onStage: (StageView?) -> Unit = {}

    init {
        isInvisible = true
        setBackgroundColor(Color.BLACK)
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) = measured()

    override fun setPadding(left: Int, top: Int, right: Int, bottom: Int) {
        super.setPadding(left, top, right, bottom)
        measured()
    }

    private fun measured() {
        val wide = width - paddingLeft - paddingRight
        val high = height - paddingTop - paddingBottom
        // Called by the constructor of the view's parent too.
        @Suppress("UNNECESSARY_SAFE_CALL")
        if (wide > 0 && high > 0) room?.value = Size(wide, high)
    }

    /** Shows and follows until it is cancelled. [press] hears the keys; without it there are none. */
    suspend fun follow(feed: StageFeed, press: ((StageKey, View) -> Unit)?) {
        try {
            combine(wished, room, ::Pair).collectLatest { (wish, size) ->
                if (wish == null || size.width == 0) {
                    clear()
                    return@collectLatest
                }
                // The bars come and go in steps.
                if (stage != null) delay(SETTLE_MS)
                val view = build(wish, size, press)
                removeAllViews()
                addView(view)
                stage = view
                isInvisible = false
                onStage(view)
                feed.follow(view)
            }
        } finally {
            clear()
        }
    }

    private suspend fun build(
        wish: StageWish,
        size: Size,
        press: ((StageKey, View) -> Unit)?
    ): StageView {
        val unit = min(size.width, size.height) / MachineLayout.SHORT
        val place = Place(0.0, 0.0, size.width / unit, size.height / unit)
        val layout = wish.look?.let { MachineLayout(it, place.width, place.height) }
        val pictures = layout?.let {
            StagePictures.load(context, it, unit, StageSettings.dress)
        }.orEmpty()
        return StageView(context, wish, layout, pictures, StageRoom(place, unit), press)
    }

    private fun clear() {
        if (stage == null) return
        removeAllViews()
        stage = null
        isInvisible = true
        onStage(null)
    }

    private companion object {
        const val SETTLE_MS = 80L
    }
}
