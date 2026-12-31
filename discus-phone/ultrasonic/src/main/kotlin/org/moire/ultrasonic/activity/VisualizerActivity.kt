/*
 * VisualizerActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.view.GestureDetector
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.google.android.material.button.MaterialButton
import kotlin.math.abs
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChangedBy
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.ThemeSettings
import org.moire.ultrasonic.util.toTrack
import org.moire.ultrasonic.visual.Visual
import org.moire.ultrasonic.visual.VisualView
import org.moire.ultrasonic.visual.lookOf
import timber.log.Timber

/**
 * The visualizer over the whole screen. A swipe to the side changes the style and a tap shows the
 * song and its buttons, which go by themselves; Back leaves.
 */
class VisualizerActivity : AppCompatActivity() {
    private val playback: PlaybackRepository by inject()
    private val images: ImageLoaderProvider by inject()
    private lateinit var picture: VisualView
    private lateinit var controls: View
    private lateinit var name: TextView
    private lateinit var play: MaterialButton
    private lateinit var touches: GestureDetector
    private var visual = Visual.parse(ThemeSettings.visualizerStyle)
    private val hide = Runnable { controls.isVisible = false }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.visualizer)
        picture = findViewById(R.id.visual_picture)
        controls = findViewById(R.id.visual_controls)
        name = findViewById(R.id.visual_name)
        play = findViewById(R.id.visual_play)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowInsetsControllerCompat(window, picture).apply {
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            hide(WindowInsetsCompat.Type.systemBars())
        }
        touches = GestureDetector(this, Touches())
        play.setOnClickListener { press { playback.togglePlayPause() } }
        findViewById<View>(R.id.visual_previous).setOnClickListener {
            press { playback.seekToPrevious() }
        }
        findViewById<View>(R.id.visual_next).setOnClickListener { press { playback.seekToNext() } }
        show()
        lifecycleScope.launch { repeatOnLifecycle(Lifecycle.State.STARTED) { follow() } }
    }

    private fun press(act: suspend () -> Unit) {
        lifecycleScope.launch { act() }
        showControls()
    }

    private suspend fun follow() {
        picture.active = true
        try {
            coroutineScope {
                launch {
                    playback.snapshot.collect {
                        picture.playing = it.isPlaying
                        play.setIconResource(
                            if (it.isPlaying) R.drawable.media_pause else R.drawable.media_start
                        )
                        play.contentDescription =
                            getString(
                                if (it.isPlaying) R.string.buttons_pause else R.string.buttons_play
                            )
                        keepOn(it.isPlaying)
                    }
                }
                launch {
                    playback.snapshot.distinctUntilChangedBy { it.currentMediaItem?.mediaId }
                        .collectLatest { showSong(it.currentMediaItem?.toTrack()) }
                }
                while (true) {
                    delay(ThemeSettings.VISUALIZER_AUTO_MS)
                    // The saved style stays the one that was chosen by hand.
                    if (ThemeSettings.visualizerAuto && picture.playing) change(1, keep = false)
                }
            }
        } finally {
            picture.active = false
        }
    }

    private fun keepOn(on: Boolean) = if (on) {
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
    } else {
        window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
    }

    private suspend fun showSong(track: Track?) {
        findViewById<TextView>(R.id.visual_song).text = track?.title
        findViewById<TextView>(R.id.visual_artist).text = SongText.artists(track?.artist)
        showControls()
        val cover = track?.let {
            runCatching { images.getImageLoader().getImage(it, large = true, COVER_PX).await() }
                .onFailure { all ->
                    if (all is CancellationException) throw all
                    Timber.i(all, "No cover for the visual")
                }.getOrNull()
        }
        picture.setLook(withContext(Dispatchers.Default) { lookOf(cover, null) })
    }

    private fun change(by: Int, keep: Boolean = true) {
        visual = visual.step(by)
        if (keep) ThemeSettings.visualizerStyle = visual.key
        show()
        if (keep) showControls()
    }

    private fun show() {
        picture.show(visual)
        name.setText(visual.title)
    }

    private fun showControls() {
        controls.isVisible = true
        controls.removeCallbacks(hide)
        controls.postDelayed(hide, HIDE_MS)
    }

    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        touches.onTouchEvent(event)
        return super.dispatchTouchEvent(event)
    }

    private inner class Touches : GestureDetector.SimpleOnGestureListener() {
        override fun onSingleTapUp(e: MotionEvent): Boolean {
            showControls()
            return true
        }

        override fun onFling(
            e1: MotionEvent?,
            e2: MotionEvent,
            velocityX: Float,
            velocityY: Float
        ): Boolean {
            val x = e2.x - (e1 ?: return false).x
            if (abs(x) < SWIPE_DP * resources.displayMetrics.density ||
                abs(x) < abs(e2.y - e1.y)
            ) {
                return false
            }
            change(if (x < 0) 1 else -1)
            return true
        }
    }

    companion object {
        private const val COVER_PX = 512
        private const val HIDE_MS = 4_000L
        private const val SWIPE_DP = 60

        fun open(context: Context) =
            context.startActivity(Intent(context, VisualizerActivity::class.java))
    }
}
