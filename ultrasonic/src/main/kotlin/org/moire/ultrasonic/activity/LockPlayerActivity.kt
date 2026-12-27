/*
 * LockPlayerActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.app.Activity
import android.app.KeyguardManager
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.graphics.Color
import android.media.AudioManager
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.os.SystemClock
import android.view.GestureDetector
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.widget.TextView
import androidx.annotation.IdRes
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.core.graphics.ColorUtils
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.core.view.isVisible
import androidx.fragment.app.commit
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.media3.common.HeartRating
import androidx.media3.common.Player
import com.google.android.material.button.MaterialButton
import com.google.android.material.button.MaterialButtonToggleGroup
import java.util.concurrent.ExecutionException
import kotlin.math.abs
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChangedBy
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.fragment.LyricsFragment
import org.moire.ultrasonic.fragment.SleepTimerDialog
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.PlaybackSnapshot
import org.moire.ultrasonic.service.RatingManager
import org.moire.ultrasonic.service.SleepState
import org.moire.ultrasonic.service.SleepTimer
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.BooleanSetting
import org.moire.ultrasonic.util.Constants
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.util.StringSetting
import org.moire.ultrasonic.util.toTrack
import org.moire.ultrasonic.view.PageBackdrop
import org.moire.ultrasonic.view.analog.AnalogLook
import org.moire.ultrasonic.view.analog.StageFeed
import org.moire.ultrasonic.view.analog.StageHost
import org.moire.ultrasonic.view.analog.StageKey
import org.moire.ultrasonic.view.analog.StageWish
import timber.log.Timber

/** Whether and how the player comes over the lock screen. */
object LockPlayer {
    const val KEY = "lock_player"
    private const val STALE_MS = 10 * 60_000L

    var on by BooleanSetting(KEY, false)

    /** The player's own page in Discus. */
    fun pageIntent(context: Context): Intent = Intent(context, MainActivity::class.java)
        .setAction(Intent.ACTION_MAIN)
        .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP)
        .putExtra(Constants.INTENT_SHOW_PLAYER, true)

    /**
     * Discus leaves the screen while music plays. When that is because the screen goes off,
     * this player waits over the lock screen. Android lets an app do so only while it was the
     * one being used.
     */
    fun onLeave(activity: Activity) {
        if (!on || activity.isChangingConfigurations || isScreenOn(activity)) return
        activity.startActivity(
            Intent(activity, LockPlayerActivity::class.java)
                .addFlags(Intent.FLAG_ACTIVITY_NO_ANIMATION)
        )
    }

    fun isScreenOn(context: Context) =
        context.getSystemService(PowerManager::class.java)?.isInteractive != false

    fun isLocked(context: Context) =
        context.getSystemService(KeyguardManager::class.java)?.isKeyguardLocked == true

    /** Music that was paused long ago is not what the phone is picked up for. */
    internal fun isStale(playing: Boolean, darkSince: Long, now: Long) =
        !playing && darkSince > 0 && now - darkSince > STALE_MS
}

/** What the player shows over the lock screen; the last one chosen is kept. */
enum class LockView(@IdRes val button: Int) {
    COVER(R.id.lock_view_cover),
    ANALOG(R.id.lock_view_analog),
    LYRICS(R.id.lock_view_lyrics);

    companion object {
        private var saved by StringSetting("lock_view")

        /** Until one is chosen here, the same as the player in Discus. */
        var now: LockView
            get() = entries.find { it.name == saved }
                ?: if (StageSettings.analog) ANALOG else COVER
            set(value) {
                saved = value.name
            }
    }
}

/**
 * The player in full screen over the lock screen. It shows and does only what is about the song
 * that plays; the queue, the menu and the rest of Discus ask to unlock the phone first. A swipe
 * up or back gives the lock screen itself, and unlocking the phone ends it.
 */
class LockPlayerActivity : AppCompatActivity() {
    private val playback: PlaybackRepository by inject()
    private val images: ImageLoaderProvider by inject()
    private val lyrics: LyricsLoader by inject()
    private val ratings: RatingManager by inject()
    private lateinit var host: StageHost
    private lateinit var touches: GestureDetector
    private var hearted = false
    private var darkSince = 0L

    private val unlocked = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) = finish()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        showOverLock()
        volumeControlStream = AudioManager.STREAM_MUSIC
        setContentView(R.layout.lock_player)
        host = findViewById(R.id.lock_stage)
        hideBars()
        touches = GestureDetector(this, SwipeUp(::finish))
        setButtons()
        host.onStage = { stage ->
            mark()
            stage?.display?.onSeek = ::seek
        }
        ContextCompat.registerReceiver(
            this,
            unlocked,
            IntentFilter(Intent.ACTION_USER_PRESENT),
            ContextCompat.RECEIVER_NOT_EXPORTED
        )
        show(LockView.now)
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                launch { host.follow(StageFeed(playback, images, lyrics)) { key, _ -> press(key) } }
                launch { followHeart() }
                launch { followColour() }
                launch { SleepTimer.shared.state.collect(::showSleep) }
                playback.snapshot.collect(::showSong)
            }
        }
    }

    override fun onStart() {
        super.onStart()
        if (!LockPlayer.isScreenOn(this)) return
        val playing = playback.snapshot.value.isPlaying
        // Not locked yet, or unlocked by something that told nobody.
        val open = !LockPlayer.isLocked(this)
        if (open || LockPlayer.isStale(playing, darkSince, SystemClock.elapsedRealtime())) finish()
    }

    override fun onStop() {
        super.onStop()
        darkSince = SystemClock.elapsedRealtime()
    }

    override fun onDestroy() {
        unregisterReceiver(unlocked)
        super.onDestroy()
    }

    /** Before the views, which may scroll or be pressed: a swipe up from the edge always counts. */
    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        val inWords = LockView.now == LockView.LYRICS &&
            event.y < findViewById<View>(R.id.lock_keys).top
        if (!inWords) touches.onTouchEvent(event)
        return super.dispatchTouchEvent(event)
    }

    private fun showOverLock() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1) {
            setShowWhenLocked(true)
        } else {
            @Suppress("DEPRECATION")
            window.addFlags(WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED)
        }
    }

    private fun hideBars() {
        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowCompat.getInsetsController(window, window.decorView).apply {
            systemBarsBehavior =
                WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            hide(WindowInsetsCompat.Type.systemBars())
        }
        ViewCompat.setOnApplyWindowInsetsListener(findViewById(R.id.lock_content)) { view, insets ->
            val cut = insets.getInsets(WindowInsetsCompat.Type.displayCutout())
            view.setPadding(cut.left, cut.top, cut.right, cut.bottom)
            insets
        }
    }

    private fun setButtons() {
        on(R.id.lock_heart) { heart() }
        on(R.id.lock_previous) { press(StageKey.PREVIOUS) }
        on(R.id.lock_play) { press(StageKey.PLAY) }
        on(R.id.lock_next_song) { press(StageKey.NEXT) }
        on(R.id.lock_unlock) { unlock() }
        on(R.id.lock_sleep) { SleepTimerDialog.show(this) }
        findViewById<MaterialButtonToggleGroup>(R.id.lock_view).apply {
            check(LockView.now.button)
            addOnButtonCheckedListener { _, id, checked ->
                if (checked) LockView.entries.find { it.button == id }?.let(::show)
            }
        }
    }

    private fun on(button: Int, act: () -> Unit) =
        findViewById<View>(button).setOnClickListener { act() }

    private fun show(view: LockView) {
        LockView.now = view
        val words = view == LockView.LYRICS
        val look = StageSettings.look.takeIf { view == LockView.ANALOG }
        host.wish = if (words) null else StageWish(look, full = true, bare = true)
        // A machine has its own.
        findViewById<View>(R.id.lock_keys).isVisible = look == null
        findViewById<View>(R.id.lock_words).isVisible = words
        findViewById<View>(R.id.lock_backdrop).isVisible = words
        val there = supportFragmentManager.findFragmentById(R.id.lock_lyrics)
        // Lyrics cost some battery, so they are only there while they are seen.
        if (words && there == null) {
            supportFragmentManager.commit { replace(R.id.lock_lyrics, LyricsFragment.overLock()) }
        } else if (!words && there != null) {
            supportFragmentManager.commit { remove(there) }
        }
    }

    private fun showSong(now: PlaybackSnapshot) {
        mark()
        findViewById<MaterialButton>(R.id.lock_play).apply {
            setIconResource(if (now.isPlaying) R.drawable.media_pause else R.drawable.media_start)
            contentDescription =
                getString(if (now.isPlaying) R.string.buttons_pause else R.string.buttons_play)
        }
        val next = now.queueInPlayOrder.getOrNull(now.currentPlayOrderIndex + 1)
            ?.mediaItem?.mediaMetadata?.title
        findViewById<TextView>(R.id.lock_next).text =
            next?.let { getString(R.string.stage_up_next, it) }
    }

    private fun showSleep(state: SleepState) {
        findViewById<MaterialButton>(R.id.lock_sleep).text = when (state.mode) {
            SleepTimer.Mode.OFF -> null
            SleepTimer.Mode.MINUTES -> SleepTimer.format(state.remainingMs)
            SleepTimer.Mode.END_OF_TRACK -> getString(R.string.lock_sleep_song)
        }
    }

    private fun mark() {
        val now = playback.snapshot.value
        host.stage?.setMarks(hearted, now.shuffleModeEnabled, now.repeatMode)
        findViewById<MaterialButton>(R.id.lock_heart)
            .setIconResource(if (hearted) R.drawable.player_heart_full else R.drawable.player_heart)
    }

    private suspend fun followHeart() = coroutineScope {
        launch {
            UltrasonicBus.ratingPublished.collect {
                val heart = it.rating as? HeartRating ?: return@collect
                val song = playback.snapshot.value.currentMediaItem?.mediaId
                if (it.success != true || it.id != song) return@collect
                hearted = heart.isHeart
                mark()
            }
        }
        playback.snapshot.distinctUntilChangedBy { it.currentMediaItem?.mediaId }.collect {
            hearted = it.currentMediaItem?.toTrack()?.starred == true
            mark()
        }
    }

    /** The cover's colour behind the lyrics, dark enough for white letters. */
    private suspend fun followColour() {
        val backdrop = findViewById<PageBackdrop>(R.id.lock_backdrop)
        playback.snapshot.distinctUntilChangedBy { it.currentMediaItem?.mediaId }.collectLatest {
            val track = it.currentMediaItem?.toTrack() ?: return@collectLatest
            val cover = try {
                images.getImageLoader().getImage(track, large = false, COLOUR_PX).await()
            } catch (e: ExecutionException) {
                Timber.i(e, "No cover for the lock screen player")
                return@collectLatest
            }
            backdrop.fadeTo(ColorUtils.blendARGB(CoverColor.dominant(cover), Color.BLACK, DARKER))
        }
    }

    private fun press(key: StageKey) {
        when (key) {
            StageKey.ANALOG -> choose(LockView.COVER)
            StageKey.VINYL -> machine(AnalogLook.VINYL)
            StageKey.CD -> machine(AnalogLook.CD)
            StageKey.CASSETTE -> machine(AnalogLook.CASSETTE)
            StageKey.HEART -> heart()
            StageKey.QUEUE, StageKey.MORE -> unlock()
            StageKey.FULL -> finish()
            else -> act { control(key) }
        }
    }

    private suspend fun PlaybackRepository.control(key: StageKey) {
        val now = snapshot.value
        when (key) {
            StageKey.PREVIOUS -> seekToPrevious()
            StageKey.NEXT -> seekToNext()
            StageKey.SHUFFLE -> setShuffleModeEnabled(!now.shuffleModeEnabled)
            StageKey.REPEAT -> setRepeatMode(afterRepeat(now.repeatMode))
            else -> togglePlayPause()
        }
    }

    private fun choose(view: LockView) =
        findViewById<MaterialButtonToggleGroup>(R.id.lock_view).check(view.button)

    private fun machine(look: AnalogLook) {
        StageSettings.look = look
        show(LockView.ANALOG)
    }

    private fun seek(part: Float) = act {
        val length = readProgress().durationMs
        if (length > 0) seekTo((part * length).toLong())
    }

    private fun act(how: suspend PlaybackRepository.() -> Unit) {
        lifecycleScope.launch { playback.how() }
    }

    private fun heart() {
        val track = playback.snapshot.value.currentMediaItem?.toTrack() ?: return
        ratings.submitRating(RatingUpdate(track.id, HeartRating(!hearted), track = track))
    }

    /** Asks for the PIN, and then opens the player's page. */
    private fun unlock() {
        val then = object : KeyguardManager.KeyguardDismissCallback() {
            override fun onDismissSucceeded() {
                startActivity(LockPlayer.pageIntent(this@LockPlayerActivity))
                finish()
            }
        }
        getSystemService(KeyguardManager::class.java)?.requestDismissKeyguard(this, then)
    }

    /** A fast swipe that goes clearly up. */
    private class SwipeUp(private val then: () -> Unit) :
        GestureDetector.SimpleOnGestureListener() {
        override fun onDown(event: MotionEvent) = true

        override fun onFling(
            start: MotionEvent?,
            end: MotionEvent,
            speedX: Float,
            speedY: Float
        ): Boolean {
            if (speedY > 0 || abs(speedY) < 2 * abs(speedX)) return false
            then()
            return true
        }
    }

    companion object {
        private const val COLOUR_PX = 200
        private const val DARKER = 0.55f

        internal fun afterRepeat(now: Int) = when (now) {
            Player.REPEAT_MODE_OFF -> Player.REPEAT_MODE_ALL
            Player.REPEAT_MODE_ALL -> Player.REPEAT_MODE_ONE
            else -> Player.REPEAT_MODE_OFF
        }
    }
}
