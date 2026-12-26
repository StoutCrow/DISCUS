/*
 * RoomActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.content.Intent
import android.os.Bundle
import android.view.View
import android.widget.ImageView
import android.widget.TextView
import androidx.annotation.StringRes
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.isInvisible
import androidx.core.view.isVisible
import androidx.core.view.updatePadding
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.google.android.material.button.MaterialButton
import com.google.android.material.slider.Slider
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.link.RoomGuest
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.FormatUtil.formatTotalDuration
import org.moire.ultrasonic.util.SongText

/** What this phone plays along with a PC. Looks like the remote for the PC. */
class RoomActivity : AppCompatActivity() {
    private val room: RoomGuest by inject()
    private val covers: ImageLoaderProvider by inject()
    private val place by lazy { findViewById<Slider>(R.id.remote_place) }
    private var isHeld = false
    private var shown: Track? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        setContentView(R.layout.remote)
        ViewCompat.setOnApplyWindowInsetsListener(findViewById(R.id.remote_page)) { page, insets ->
            val bars = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
            )
            page.updatePadding(bars.left, bars.top, bars.right, bars.bottom)
            insets
        }
        listOf(
            R.id.remote_message,
            R.id.remote_shuffle,
            R.id.remote_repeat,
            R.id.remote_volume,
            R.id.remote_volume_name
        ).forEach { findViewById<View>(it).isVisible = false }
        findViewById<View>(R.id.remote_player).isVisible = true
        setButtons()
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                launch { room.view.collect { if (it == null) finish() else show(it) } }
                while (true) {
                    showPlace()
                    delay(PLACE_MS)
                }
            }
        }
    }

    private fun setButtons() {
        on(R.id.remote_close) { finish() }
        on(R.id.remote_previous) { room.press("previous") }
        on(R.id.remote_next) { room.press("next") }
        on(R.id.remote_play) {
            room.press(if (room.view.value?.play?.playing == true) "pause" else "play")
        }
        findViewById<MaterialButton>(R.id.remote_queue_button).apply {
            isCheckable = false
            setText(R.string.room_leave)
            setOnClickListener { room.leave() }
        }
        place.addOnSliderTouchListener(object : Slider.OnSliderTouchListener {
            override fun onStartTrackingTouch(slider: Slider) {
                isHeld = true
            }

            override fun onStopTrackingTouch(slider: Slider) {
                isHeld = false
                room.press("seek", slider.value.toLong())
            }
        })
        place.addOnChangeListener { _, value, byUser ->
            if (!byUser) return@addOnChangeListener
            // By a screen reader or the arrow keys there is no letting go.
            if (isHeld) showTime(value.toLong()) else room.press("seek", value.toLong())
        }
    }

    private fun on(button: Int, act: () -> Unit) =
        findViewById<View>(button).setOnClickListener { act() }

    private fun show(view: RoomGuest.View) {
        val song = view.play.song
        text(R.id.remote_title).text = getString(R.string.room_with, view.pc)
        text(R.id.remote_song).text = song?.title ?: getString(R.string.remote_nothing)
        text(R.id.remote_artist).text = problem(view)?.let(::getString)
            ?: SongText.line(SongText.artists(song?.artist), song?.album)
        val isPlaying = view.play.playing
        findViewById<MaterialButton>(R.id.remote_play).apply {
            setIconResource(if (isPlaying) R.drawable.media_pause else R.drawable.media_start)
            contentDescription =
                getString(if (isPlaying) R.string.buttons_pause else R.string.buttons_play)
        }
        if (view.track != shown) {
            shown = view.track
            val cover = findViewById<ImageView>(R.id.remote_cover)
            covers.getImageLoader()
                .loadImage(cover, view.track, true, 0, R.drawable.ic_library_album)
        }
        showPlace()
    }

    @StringRes
    private fun problem(view: RoomGuest.View): Int? = when {
        !view.isConnected -> R.string.room_lost
        view.state == RoomGuest.State.WAITING -> R.string.room_waiting
        view.state == RoomGuest.State.NO_SONG -> R.string.room_no_song
        view.state == RoomGuest.State.ERROR -> R.string.room_error
        else -> null
    }

    private fun showPlace() {
        val length = length()
        place.isInvisible = length == null
        val at = room.positionMs() ?: 0
        if (isHeld) return
        if (length != null) {
            // Never a value outside of the slider, not even between the two lines.
            place.value = 0f
            place.valueTo = length.toFloat()
            place.value = at.toFloat().coerceIn(0f, place.valueTo)
        }
        showTime(at)
    }

    private fun length() =
        room.view.value?.play?.song?.durationSec?.takeIf { it > 0 }?.let { it * SECOND_MS }

    private fun showTime(at: Long) {
        text(R.id.remote_time).text = SongText.line(
            formatTotalDuration(at, true),
            length()?.let { formatTotalDuration(it, true) }
        )
    }

    private fun text(id: Int) = findViewById<TextView>(id)

    companion object {
        private const val PLACE_MS = 500L
        private const val SECOND_MS = 1_000L

        /** The room that was shown last: closing its page leaves it closed. */
        private var opened: String? = null

        /** Listens for rooms, and shows each once, as soon as [page] is in front. */
        fun openFrom(page: AppCompatActivity, room: RoomGuest) = page.lifecycleScope.launch {
            room.start()
            page.repeatOnLifecycle(Lifecycle.State.RESUMED) {
                val rooms = room.view.map { it?.play?.id }
                rooms.filterNotNull().distinctUntilChanged().collect {
                    if (it == opened) return@collect
                    opened = it
                    page.startActivity(Intent(page, RoomActivity::class.java))
                }
            }
        }
    }
}
