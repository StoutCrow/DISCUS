/*
 * StandbyScreen.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.graphics.Bitmap
import android.view.View
import android.view.ViewGroup
import android.widget.ProgressBar
import android.widget.TextView
import androidx.core.view.isVisible
import com.google.android.material.button.MaterialButton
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
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.service.PlaybackProgress
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.CarSettings
import org.moire.ultrasonic.util.RichMotion
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.toTrack
import timber.log.Timber

/**
 * A machine that plays the song, the time and the song's name: what car mode shows while nobody
 * touches it, and what Android's screen saver shows while the phone charges.
 */
class StandbyScreen(
    private val root: View,
    private val playback: PlaybackRepository,
    private val images: ImageLoaderProvider,
    private val lyrics: LyricsLoader
) {
    private val content: View = root.findViewById(R.id.car_standby_content)
    private val place: ViewGroup = root.findViewById(R.id.car_deck)
    private val clock: View = root.findViewById(R.id.car_standby_clock)
    private val title: TextView = root.findViewById(R.id.car_standby_title)
    private val artist: TextView = root.findViewById(R.id.car_standby_artist)
    private val progress: ProgressBar = root.findViewById(R.id.car_standby_progress)
    private val line: TextView = root.findViewById(R.id.car_standby_line)
    private val nextLine: TextView = root.findViewById(R.id.car_standby_next_line)
    private val switches: View = root.findViewById(R.id.car_switches)
    private val clockSwitch: MaterialButton = root.findViewById(R.id.car_clock)

    private val shown = MutableStateFlow(false)
    private val deckCount = MutableStateFlow(0)
    private var moves = false
    private var cover: Bitmap? = null
    private var words = LyricsDoc.EMPTY
    private lateinit var deck: DeckView

    init {
        progress.max = STEPS
        showDeck(CarSettings.look)
        showClock(CarSettings.clock)
        LOOKS.forEach { (id, look) ->
            root.findViewById<View>(id).setOnClickListener { showDeck(look) }
        }
        clockSwitch.setOnClickListener { showClock(!CarSettings.clock) }
    }

    fun show(on: Boolean) {
        root.isVisible = on
        if (!on) showSwitches(false)
        shown.value = on
    }

    fun showSwitches(on: Boolean) {
        switches.isVisible = on
    }

    private fun showDeck(look: StandbyLook) {
        CarSettings.look = look
        place.removeAllViews()
        deck = look.create(root.context).also {
            it.title = title.text.toString()
            it.setCover(cover)
            it.setMoving(moves)
            place.addView(it)
        }
        LOOKS.forEach { (id, which) ->
            root.findViewById<MaterialButton>(id).isChecked = which == look
        }
        // The new one has to hear how the song stands.
        deckCount.value++
    }

    private fun showClock(on: Boolean) {
        CarSettings.clock = on
        clock.isVisible = on
        clockSwitch.isChecked = on
    }

    /** Follows the song until it is cancelled. Nothing moves while the page is hidden. */
    suspend fun follow() = coroutineScope {
        launch {
            combine(shown, RichMotion.light) { on, light -> on && light }.collect {
                moves = it
                deck.setMoving(it)
            }
        }
        launch {
            playback.snapshot.map { it.currentMediaItem }
                .distinctUntilChanged { old, new -> old?.mediaId == new?.mediaId }
                .collectLatest { showSong(it?.toTrack()) }
        }
        launch { shown.collectLatest { if (it) wander() } }
        followProgress()
    }

    private suspend fun showSong(track: Track?) {
        title.text = track?.title.orEmpty()
        artist.text = SongText.artists(track?.artist)
        deck.title = track?.title.orEmpty()
        showWords(LyricsDoc.EMPTY)
        cover = track?.let { load(it) }
        deck.setCover(cover)
        track?.let { showWords(lyrics.load(it)) }
    }

    /** Only lyrics that follow the song: the others would say nothing about where it is. */
    private suspend fun showWords(doc: LyricsDoc) {
        words = if (doc.synced) doc else LyricsDoc.EMPTY
        line.isVisible = !words.isEmpty
        nextLine.isVisible = !words.isEmpty
        showLine(playback.readProgress().currentPositionMs)
    }

    /** Shows the line sung at [positionMs]. Returns how long it stays, at most [CHECK_MS]. */
    private fun showLine(positionMs: Long): Long {
        val at = words.lineIndexAt(positionMs)
        val next = words.lines.getOrNull(at + 1)
        line.text = words.lines.getOrNull(at)?.text.orEmpty()
        nextLine.text = next?.text.orEmpty()
        return ((next?.timeMs ?: Long.MAX_VALUE) - positionMs).coerceIn(SOON_MS, CHECK_MS)
    }

    private suspend fun load(track: Track): Bitmap? = runCatching {
        images.getImageLoader().getImage(track, large = true, COVER_PX).await()
    }.onFailure {
        if (it is CancellationException) throw it
        Timber.i(it, "No cover for the standby screen")
    }.getOrNull()

    private suspend fun followProgress() {
        val song = playback.snapshot
            .map { Triple(it.isPlaying, it.speed, it.currentMediaItem?.mediaId) }
        combine(shown, deckCount, song, ::Triple).distinctUntilChanged()
            .collectLatest { (on, _, state) ->
                val (playing, speed) = state
                deck.setPlaying(playing)
                while (on) {
                    val now = playback.readProgress()
                    showProgress(now, speed)
                    val stays = showLine(now.currentPositionMs)
                    if (!playing) break
                    delay(stays)
                }
            }
    }

    private fun showProgress(now: PlaybackProgress, speed: Float) {
        val known = now.durationMs > 0
        progress.progress =
            if (known) (now.currentPositionMs * STEPS / now.durationMs).toInt() else 0
        deck.at(now.currentPositionMs, now.durationMs, speed)
    }

    /** The same picture for hours leaves traces on some screens, so it never stays quite still. */
    private suspend fun wander() {
        val step = STEP_DP * root.resources.displayMetrics.density
        var at = 0
        while (true) {
            val (x, y) = PLACES[at++ % PLACES.size]
            content.translationX = x * step
            content.translationY = y * step
            delay(WANDER_MS)
        }
    }

    private companion object {
        val LOOKS = mapOf(
            R.id.car_look_vinyl to StandbyLook.VINYL,
            R.id.car_look_cd to StandbyLook.CD,
            R.id.car_look_cassette to StandbyLook.CASSETTE
        )
        val PLACES = listOf(0 to 0, 1 to 0, 1 to 1, 0 to 1, -1 to 1, -1 to 0, -1 to -1, 0 to -1)
        const val STEP_DP = 6
        const val STEPS = 1_000
        const val COVER_PX = 600
        const val CHECK_MS = 1_000L
        const val SOON_MS = 100L
        const val WANDER_MS = 60_000L
    }
}
