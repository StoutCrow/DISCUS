/*
 * TvStage.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.graphics.Color
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import androidx.core.view.children
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.repeatOnLifecycle
import androidx.media3.common.Player
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.tv.visual.TvVisualBackdrop
import org.moire.ultrasonic.tv.visual.TvVisualPalette
import org.moire.ultrasonic.tv.visual.Visual
import org.moire.ultrasonic.tv.visual.canVisualize
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.util.toTrack
import org.moire.ultrasonic.view.analog.AnalogLook
import org.moire.ultrasonic.view.analog.StageFeed
import org.moire.ultrasonic.view.analog.StageHost
import org.moire.ultrasonic.view.analog.StageKey
import org.moire.ultrasonic.view.analog.StageView
import org.moire.ultrasonic.view.analog.StageWish

/**
 * The player over the whole screen: a large cover, or in Analog mode a record player, CD player
 * or tape deck whose keys the remote moves among. The drawing is the phone's.
 */
class TvStage(host: TvActivity) : TvScreen(host) {
    private val stageHost = StageHost(host)
    private val scrim = View(host).apply {
        setBackgroundColor(SCRIM_COLOR)
        isVisible = false
    }
    override val view = FrameLayout(host).apply {
        setBackgroundColor(Color.BLACK)
        addView(
            scrim,
            FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.MATCH_PARENT
            )
        )
        addView(
            stageHost,
            FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.MATCH_PARENT
            )
        )
    }
    override val bare = true
    private var backdrop: TvVisualBackdrop? = null
    private var backdropJob: Job? = null
    private var currentAccent = 0

    /** The key that had the focus, so that a rebuilt machine gives it back. */
    private var at = StageKey.PLAY

    override fun start() {
        view.keepScreenOn = true
        stageHost.onStage = { it?.let(::ready) }
        show()
        val feed = StageFeed(host.playback, host.images, host.lyrics)
        scope.launch {
            host.repeatOnLifecycle(Lifecycle.State.STARTED) {
                launch { host.playback.snapshot.collect { showMarks() } }
                launch { followComplexLook() }
                stageHost.follow(feed) { key, _ -> press(key) }
            }
        }
    }

    override fun onShow() {
        val complex = TvStyleSettings.isComplex
        val visualReady = visualBehind
        scrim.isVisible = visualReady
        if (visualReady) {
            val active = backdrop ?: TvVisualBackdrop(host).also {
                it.attach(view)
                backdrop = it
            }
            backdropJob?.cancel()
            backdropJob = scope.launch {
                host.repeatOnLifecycle(Lifecycle.State.STARTED) {
                    active.start(this, host.playback)
                }
            }
        } else {
            backdropJob?.cancel()
            backdropJob = null
            backdrop?.detach(view)
            backdrop = null
        }
        if (!complex && stageHost.wish?.look != null) {
            show()
        }
        stageHost.stage?.let(::applyComplexStage)
    }

    override fun onHide() {
        backdropJob?.cancel()
        backdropJob = null
        backdrop?.stop()
    }

    private val visualBehind
        get() = TvStyleSettings.isComplex && canVisualize(host) &&
            TvStyleSettings.visual != Visual.OFF

    private fun show() {
        val track = host.playback.snapshot.value.currentMediaItem?.toTrack()
        val look = resolvedLook(track?.year)
        stageHost.wish = StageWish(look, full = true)
    }

    private fun resolvedLook(year: Int?): AnalogLook? =
        TvStyleSettings.resolvedAnalogLook(StageSettings.analog, year, StageSettings.look)

    private fun keys(stage: StageView) = stage.children.filter { it.isClickable }

    private fun key(stage: StageView, key: StageKey): View? {
        // The play key is named after what it would do now.
        val names = if (key == StageKey.PLAY) {
            listOf(text(R.string.buttons_play), text(R.string.buttons_pause))
        } else {
            listOf(text(key.label))
        }
        return keys(stage).firstOrNull { it.contentDescription in names }
    }

    private fun ready(stage: StageView) {
        keys(stage).forEach { it.foreground = host.getDrawable(R.drawable.tv_ring) }
        applyComplexStage(stage)
        showMarks()
        stage.showKeys(true)
        syncAnalogKey(stage)
        stage.post { focusKey(stage) }
    }

    private fun focusKey(stage: StageView) {
        val target = key(stage, at) ?: key(stage, StageKey.PLAY)
        target?.requestFocus()
    }

    private fun applyComplexStage(stage: StageView) {
        val complex = TvStyleSettings.isComplex
        stage.setBackgroundColor(
            if (visualBehind) Color.TRANSPARENT else Color.BLACK
        )
        stage.display.richLyrics = TvStyleSettings.useRichLyrics
        stage.display.accentColor = if (TvStyleSettings.useCoverColor) currentAccent else 0
        stage.setRichDisc(complex)
        syncAnalogKey(stage)
        stage.display.invalidate()
    }

    private fun syncAnalogKey(stage: StageView) {
        if (!TvStyleSettings.allowAnalogDecks) {
            key(stage, StageKey.ANALOG)?.isVisible = false
        }
    }

    private suspend fun followComplexLook() {
        host.playback.snapshot
            .map { it.currentMediaItem }
            .distinctUntilChanged { old, new -> old?.mediaId == new?.mediaId }
            .collectLatest { item ->
                if (!TvStyleSettings.isComplex) return@collectLatest
                val track = item?.toTrack()
                val desiredLook = resolvedLook(track?.year)
                if (desiredLook != stageHost.wish?.look) {
                    stageHost.wish = StageWish(desiredLook, full = true)
                }
                val cover = track?.let { loadCover(it) }
                currentAccent = TvVisualPalette.uiAccent(
                    host,
                    cover,
                    TvStyleSettings.albumAccent
                )
                stageHost.stage?.let {
                    it.display.accentColor = currentAccent
                    it.display.invalidate()
                }
                backdrop?.setLook(
                    TvVisualPalette.fromCover(host, cover, TvStyleSettings.albumAccent)
                )
            }
    }

    private suspend fun loadCover(track: Track) = runCatching {
        host.images.getImageLoader().getImage(track, large = true, 512).await()
    }.getOrNull()

    private fun showMarks() {
        val now = host.playback.snapshot.value
        stageHost.stage?.setMarks(
            now.currentMediaItem?.toTrack()?.starred == true,
            now.shuffleModeEnabled,
            now.repeatMode
        )
    }

    /** A cover's keys go away by themselves; any button of the remote brings them back. */
    override fun onUse() {
        val stage = stageHost.stage ?: return
        val hidden = keys(stage).none(View::isVisible)
        stage.showKeys(true)
        syncAnalogKey(stage)
        if (hidden) focusKey(stage)
    }

    private fun press(key: StageKey) {
        if (!TvStyleSettings.allowAnalogDecks && key in ANALOG_KEYS) return
        at = key
        val playback = host.playback
        when (key) {
            StageKey.ANALOG -> {
                StageSettings.analog = !StageSettings.analog
                at = StageKey.PLAY
                show()
            }

            StageKey.VINYL -> machine(AnalogLook.VINYL)

            StageKey.CD -> machine(AnalogLook.CD)

            StageKey.CASSETTE -> machine(AnalogLook.CASSETTE)

            StageKey.PREVIOUS -> scope.launch { host.transport(Transport.PREVIOUS) }

            StageKey.PLAY -> scope.launch { host.transport(Transport.TOGGLE) }

            StageKey.NEXT -> scope.launch { host.transport(Transport.NEXT) }

            StageKey.QUEUE -> host.push(TvQueue(host))

            StageKey.FULL -> host.pop()

            StageKey.HEART, StageKey.SHUFFLE, StageKey.REPEAT, StageKey.MORE -> onSong(key)
        }
    }

    /** The small keys: what they do to the song or the queue. */
    private fun onSong(key: StageKey) {
        val playback = host.playback
        val now = playback.snapshot.value
        val track = now.currentMediaItem?.toTrack()
        when (key) {
            StageKey.HEART -> if (track != null && !host.activeServer.isOffline()) {
                toggleHeart(track)
                showMarks()
            }

            StageKey.SHUFFLE -> scope.launch {
                playback.setShuffleModeEnabled(!now.shuffleModeEnabled)
            }

            StageKey.REPEAT -> scope.launch {
                playback.setRepeatMode(
                    when (now.repeatMode) {
                        Player.REPEAT_MODE_OFF -> Player.REPEAT_MODE_ALL
                        Player.REPEAT_MODE_ALL -> Player.REPEAT_MODE_ONE
                        else -> Player.REPEAT_MODE_OFF
                    }
                )
            }

            else -> track?.let { songMenu(it, playing = true, changed = ::showMarks) }
        }
    }

    private fun machine(look: AnalogLook) {
        StageSettings.look = look
        show()
    }

    private companion object {
        const val SCRIM_COLOR = 0x88000000.toInt()
        val ANALOG_KEYS = setOf(
            StageKey.ANALOG,
            StageKey.VINYL,
            StageKey.CD,
            StageKey.CASSETTE
        )
    }
}
