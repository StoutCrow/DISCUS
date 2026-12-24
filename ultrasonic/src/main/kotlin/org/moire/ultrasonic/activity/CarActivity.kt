/*
 * CarActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.content.Context
import android.content.Intent
import android.media.AudioManager
import android.os.Bundle
import android.view.GestureDetector
import android.view.MotionEvent
import android.view.View
import android.widget.ImageView
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.core.view.isInvisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.google.android.material.button.MaterialButton
import kotlin.math.abs
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.service.Mix
import org.moire.ultrasonic.service.Mixes
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.service.RadioStarter
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.PowerMonitor
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.util.toTrack
import org.moire.ultrasonic.view.CarLayout
import org.moire.ultrasonic.view.StandbyScreen

/**
 * Car mode: a few buttons, large enough to hit without looking twice. Left alone, it rests and
 * shows the [StandbyScreen]; opened as standby, it rests from the start.
 */
class CarActivity : AppCompatActivity() {
    private val playback: PlaybackRepository by inject()
    private val images: ImageLoaderProvider by inject()
    private val queue: PlaybackQueueActions by inject()
    private val mixes: Mixes by inject()
    private val lyrics: LyricsLoader by inject()
    private val radio: RadioStarter by inject()

    private lateinit var page: CarLayout
    private lateinit var standby: StandbyScreen

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        volumeControlStream = AudioManager.STREAM_MUSIC
        setContentView(R.layout.car)
        page = findViewById(R.id.car_page)
        standby = StandbyScreen(findViewById(R.id.car_standby), playback, images, lyrics)
        hideBars()
        setButtons()
        page.onRest = ::onRest
        listenOnStandby()
        val rests = savedInstanceState?.getBoolean(RESTS) ?: intent.getBooleanExtra(RESTS, false)
        if (rests) page.rest() else page.restLater()
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                launch { standby.follow() }
                launch { followSong() }
                followScreen()
            }
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putBoolean(RESTS, page.resting)
    }

    private fun hideBars() {
        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowCompat.getInsetsController(window, window.decorView).apply {
            systemBarsBehavior =
                WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            hide(WindowInsetsCompat.Type.systemBars())
        }
        ViewCompat.setOnApplyWindowInsetsListener(page) { view, insets ->
            val cut = insets.getInsets(WindowInsetsCompat.Type.displayCutout())
            view.setPadding(cut.left, cut.top, cut.right, cut.bottom)
            insets
        }
    }

    private fun onRest(rests: Boolean) {
        findViewById<View>(R.id.car_controls).isInvisible = rests
        standby.show(rests)
    }

    /** A tap brings the buttons back, a swipe up the switches for the look. */
    private fun listenOnStandby() {
        val view = findViewById<View>(R.id.car_standby)
        val touches = GestureDetector(
            this,
            object : GestureDetector.SimpleOnGestureListener() {
                override fun onDown(event: MotionEvent) = true

                override fun onSingleTapUp(event: MotionEvent) = view.performClick()

                override fun onFling(
                    start: MotionEvent?,
                    end: MotionEvent,
                    speedX: Float,
                    speedY: Float
                ): Boolean {
                    if (abs(speedY) > abs(speedX)) standby.showSwitches(speedY < 0)
                    return true
                }
            }
        )
        view.setOnClickListener { page.wake() }
        view.setOnTouchListener { _, event -> touches.onTouchEvent(event) }
    }

    private fun setButtons() {
        findViewById<View>(R.id.car_close).setOnClickListener { finish() }
        on(R.id.car_previous) { playback.seekToPrevious() }
        on(R.id.car_play) { playback.togglePlayPause() }
        on(R.id.car_next) { playback.seekToNext() }
        on(R.id.car_favourites) { play(R.string.mix_favourites_empty) { songsOf(Mix.FAVOURITES) } }
        on(R.id.car_on_repeat) { play(R.string.mix_on_repeat_empty) { songsOf(Mix.ON_REPEAT) } }
        on(R.id.car_shuffle) { play(R.string.radio_failed, radio::everything) }
    }

    private fun on(button: Int, act: suspend () -> Unit) =
        findViewById<View>(button).setOnClickListener { lifecycleScope.launch { act() } }

    private fun songsOf(mix: Mix) = mixes.load(mix, fresh = true)

    private suspend fun play(empty: Int, songs: () -> List<Track>) {
        val tracks = withContext(Dispatchers.IO) { songs() }
        if (tracks.isEmpty()) {
            toast(getString(empty), this)
        } else {
            queue.add(tracks, QueueInsertionMode.CLEAR, autoPlay = true)
        }
    }

    private suspend fun followSong() {
        val title = findViewById<TextView>(R.id.car_title)
        val artist = findViewById<TextView>(R.id.car_artist)
        val cover = findViewById<ImageView>(R.id.car_cover)
        val play = findViewById<MaterialButton>(R.id.car_play)
        var shown: String? = null
        playback.snapshot.collect { now ->
            play.setIconResource(
                if (now.isPlaying) R.drawable.media_pause else R.drawable.media_start
            )
            play.contentDescription = getString(
                if (now.isPlaying) R.string.buttons_pause else R.string.buttons_play
            )
            val track = now.currentMediaItem?.toTrack()
            if (track?.id == shown && shown != null) return@collect
            shown = track?.id
            title.text = track?.title ?: getString(R.string.car_no_song)
            artist.text = SongText.artists(track?.artist)
            if (track == null) {
                cover.setImageDrawable(null)
            } else {
                images.executeOn { it.loadImage(cover, track, true, COVER_PX) }
            }
        }
    }

    /**
     * The screen stays on for car mode. Resting without a cable and without music, it may go
     * off: nothing is worth the battery then.
     */
    private suspend fun followScreen() {
        val playing = playback.snapshot.map { it.isPlaying }.distinctUntilChanged()
        combine(playing, PowerMonitor.state) { plays, power -> plays || power.charging }
            .distinctUntilChanged()
            .collect { page.keepScreenOn = it }
    }

    companion object {
        private const val RESTS = "rests"
        private const val COVER_PX = 720

        fun open(context: Context, standby: Boolean = false) = context.startActivity(
            Intent(context, CarActivity::class.java).putExtra(RESTS, standby)
        )
    }
}
