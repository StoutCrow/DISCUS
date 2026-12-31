/*
 * TvVisualizer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

@file:Suppress("MagicNumber") // the sizes and waits of docs/visualizers.md

package org.moire.ultrasonic.tv.visual

import android.animation.ValueAnimator
import android.app.ActivityManager
import android.content.Context
import android.opengl.GLSurfaceView
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.ImageButton
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.Job
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.SoundLevels
import org.moire.ultrasonic.tv.Transport
import org.moire.ultrasonic.tv.TvActivity
import org.moire.ultrasonic.tv.TvScreen
import org.moire.ultrasonic.tv.TvStyleSettings
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.toTrack

private const val HIDE_MS = 5_000L

/** The visuals need OpenGL ES 3. */
fun canVisualize(context: Context): Boolean {
    val manager = context.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager
    return manager.deviceConfigurationInfo.reqGlEsVersion >= 0x30000
}

/**
 * Full screen visuals that move with the music. Left and right change the visual, OK shows
 * the controls, Back hides them and then leaves.
 */
class TvVisualizer(host: TvActivity) : TvScreen(host) {
    override val view = inflateDark(R.layout.tv_visualizer) as FrameLayout
    override val bare = true
    private val renderer = VisualRenderer(host.resources)
    private val picture = GLSurfaceView(host)
    private val controls: View = view.findViewById(R.id.tv_visual_controls)
    private val name: TextView = view.findViewById(R.id.tv_visual_name)
    private val song: TextView = view.findViewById(R.id.tv_visual_song)
    private val artist: TextView = view.findViewById(R.id.tv_visual_artist)
    private val play: ImageButton = view.findViewById(R.id.tv_visual_play)
    private var hiding: Job? = null
    private var visual = TvStyleSettings.visual.takeIf { it != Visual.OFF } ?: Visual.GROOVES
    private var deaf = false

    override fun start() {
        picture.setEGLContextClientVersion(3)
        picture.setRenderer(renderer)
        picture.renderMode = GLSurfaceView.RENDERMODE_WHEN_DIRTY
        view.addView(
            picture,
            0,
            FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.MATCH_PARENT
            )
        )
        renderer.wanted = visual
        renderer.reactivity = TvStyleSettings.reactivity.gain
        renderer.calm = !ValueAnimator.areAnimatorsEnabled() || TvStyleSettings.reduceEffects
        renderer.onDeaf = { now ->
            picture.post {
                deaf = now
                show()
            }
        }
        picture.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ ->
            renderer.scale = if (picture.height > 1080) 0.5f else 0.75f
        }
        setButtons()
        controls.isVisible = false
        show()
        scope.launch { host.repeatOnLifecycle(Lifecycle.State.STARTED) { run() } }
    }

    private suspend fun run() {
        SoundLevels.soundWanted = true
        renderer.wake()
        picture.onResume()
        try {
            coroutineScope {
                launch { follow() }
                launch { followSong() }
                launch { followTime() }
                launch { changeByItself() }
                drive()
                awaitCancellation()
            }
        } finally {
            SoundLevels.soundWanted = false
            picture.onPause()
            view.keepScreenOn = false
        }
    }

    /** Asks for pictures, until paused and nothing moves any more. */
    private suspend fun drive() {
        var asleep = false
        while (true) {
            if (renderer.drained && !renderer.playing) {
                asleep = true
                delay(ASLEEP_MS)
                continue
            }
            if (asleep) renderer.wake()
            asleep = false
            picture.requestRender()
            delay(
                when {
                    renderer.calm -> CALM_MS
                    renderer.halfRate -> HALF_MS
                    else -> FULL_MS
                }
            )
        }
    }

    private suspend fun follow() {
        host.playback.snapshot.collect { now ->
            renderer.playing = now.isPlaying
            view.keepScreenOn = now.isPlaying
            play.setImageResource(
                if (now.isPlaying) R.drawable.media_pause else R.drawable.media_start
            )
            if (now.currentMediaItem == null) host.pop()
        }
    }

    private suspend fun changeByItself() {
        while (true) {
            delay(TvStyleSettings.AUTO_VISUAL_MS)
            if (!TvStyleSettings.autoVisual || !renderer.playing) continue
            // The saved choice stays the one that was picked by hand.
            visual = visual.stepDrawn(1)
            renderer.wanted = visual
            renderer.wake()
        }
    }

    private suspend fun followTime() {
        while (true) {
            renderer.songSeconds = host.playback.readProgress().currentPositionMs / 1000.0
            delay(if (renderer.playing) HALF_MS else ASLEEP_MS)
        }
    }

    private suspend fun followSong() {
        host.playback.snapshot
            .map { it.currentMediaItem }
            .distinctUntilChanged { old, new -> old?.mediaId == new?.mediaId }
            .collectLatest { item ->
                val track = item?.toTrack() ?: return@collectLatest
                song.text = track.title
                artist.text = SongText.artists(track.artist)
                show()
                renderer.look = TvVisualPalette.loadLook(
                    host,
                    host.images,
                    track,
                    TvStyleSettings.albumAccent
                )
                renderer.wake()
            }
    }

    private fun setButtons() {
        fun on(id: Int, act: suspend () -> Unit) =
            view.findViewById<View>(id).setOnClickListener { scope.launch { act() } }
        on(R.id.tv_visual_previous) { host.transport(Transport.PREVIOUS) }
        on(R.id.tv_visual_play) { host.transport(Transport.TOGGLE) }
        on(R.id.tv_visual_next) { host.transport(Transport.NEXT) }
    }

    private fun show() {
        name.text = if (deaf) {
            host.getString(R.string.tv_visual_no_sound)
        } else {
            text(visual.title)
        }
        if (!controls.isVisible) {
            controls.isVisible = true
            play.post { play.requestFocus() }
        }
        hideLater()
    }

    private fun hideLater() {
        hiding?.cancel()
        hiding = scope.launch {
            delay(HIDE_MS)
            hide()
        }
    }

    private fun hide() {
        hiding?.cancel()
        controls.isVisible = false
        view.requestFocus()
    }

    override fun onUse() {
        // Only keeps them up: showing them here would take left and right from the visuals.
        if (controls.isVisible) hideLater()
    }

    override fun onKey(keyCode: Int): Boolean {
        if (controls.isVisible) return false
        when (keyCode) {
            KeyEvent.KEYCODE_DPAD_LEFT -> change(-1)

            KeyEvent.KEYCODE_DPAD_RIGHT -> change(1)

            KeyEvent.KEYCODE_DPAD_CENTER,
            KeyEvent.KEYCODE_ENTER,
            KeyEvent.KEYCODE_DPAD_UP,
            KeyEvent.KEYCODE_DPAD_DOWN -> show()

            else -> return false
        }
        return true
    }

    override fun onBack(): Boolean {
        if (!controls.isVisible) return false
        hide()
        return true
    }

    private fun change(by: Int) {
        visual = visual.stepDrawn(by)
        TvStyleSettings.visual = visual
        renderer.wanted = visual
        renderer.wake()
    }

    private companion object {
        const val FULL_MS = 15L
        const val HALF_MS = 33L
        const val CALM_MS = 50L
        const val ASLEEP_MS = 100L
    }
}
