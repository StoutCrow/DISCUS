/*
 * PlayerStage.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import android.annotation.SuppressLint
import android.provider.Settings as AndroidSettings
import android.view.GestureDetector
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import androidx.activity.ComponentActivity
import androidx.activity.OnBackPressedCallback
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.core.view.isInvisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.onStart
import kotlinx.coroutines.launch
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.PlaybackSnapshot
import org.moire.ultrasonic.service.TapeDeck
import org.moire.ultrasonic.util.PowerMonitor
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.util.toTrack

/** Every touch and key in the app: left alone for a while, the player goes full screen. */
object UserTouch {
    val seen =
        MutableSharedFlow<Unit>(
            extraBufferCapacity = 1,
            onBufferOverflow = BufferOverflow.DROP_OLDEST
        )
}

/**
 * Lies over the player's [page]: the machine in Analog mode, and either look over the whole
 * screen when nobody touched the phone for a while.
 */
class PlayerStage(
    private val activity: ComponentActivity,
    private val owner: LifecycleOwner,
    private val page: View,
    private val playback: PlaybackRepository
) {
    private val content: ViewGroup = activity.findViewById(android.R.id.content)
    private val host = StageHost(activity)
    private val bars = WindowCompat.getInsetsController(activity.window, content)
    private val full = MutableStateFlow(turning)
    private val analog = MutableStateFlow(StageSettings.lookNow)
    private val hidden = MutableStateFlow(false)
    private val back = object : OnBackPressedCallback(false) {
        override fun handleOnBackPressed() = leave()
    }

    /** The queue or the lyrics are open on the page. */
    var covered: Boolean by hidden::value

    /** A swipe over the stage, up or down. */
    var onSwipe: (up: Boolean) -> Unit = {}
    var onStage: (StageView?) -> Unit = {}

    fun start(feed: StageFeed, press: (StageKey, View) -> Unit) {
        content.addView(
            host,
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.MATCH_PARENT
        )
        activity.onBackPressedDispatcher.addCallback(owner, back)
        bars.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        ViewCompat.setOnApplyWindowInsetsListener(host) { view, insets ->
            val cut = WindowInsetsCompat.Type.displayCutout()
            val type = if (full.value) cut else cut or WindowInsetsCompat.Type.systemBars()
            val room = insets.getInsets(type)
            view.setPadding(room.left, room.top, room.right, room.bottom)
            insets
        }
        host.onStage = { stage ->
            page.isInvisible = stage != null
            stage?.display?.onSeek = { part ->
                owner.lifecycleScope.launch {
                    playback.seekTo((part * playback.readProgress().durationMs).toLong())
                }
            }
            onStage(stage)
        }
        listen()
        owner.lifecycleScope.launch {
            owner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                launch { combine(analog, hidden, full, ::wish).collect { host.wish = it } }
                launch {
                    playback.snapshot
                        .map { resolveAnalog(it) }
                        .distinctUntilChanged()
                        .collect { if (StageSettings.eraDependent) analog.value = it }
                }
                launch { full.collect(::showFull) }
                launch { UserTouch.seen.onStart { emit(Unit) }.collectLatest { waitForNobody() } }
                launch { stayAwake() }
                host.follow(feed, press)
            }
        }
    }

    private fun wish(look: AnalogLook?, hidden: Boolean, full: Boolean): StageWish? = when {
        hidden -> null
        look != null || full -> StageWish(look, full)
        else -> null
    }

    private suspend fun waitForNobody() {
        val after = StageSettings.afterSeconds * SECOND_MS
        if (after <= 0) return
        // Just before the screen would go off, or it would never come to it.
        val screen = AndroidSettings.System.getInt(
            activity.contentResolver,
            AndroidSettings.System.SCREEN_OFF_TIMEOUT,
            Int.MAX_VALUE
        )
        delay(min(after, max(screen - EARLY_MS, SHORTEST_MS)))
        // A menu or a question is open.
        while (!activity.hasWindowFocus()) delay(SECOND_MS)
        if (playback.snapshot.value.currentMediaItem != null && !covered) full.value = true
    }

    private suspend fun stayAwake() = combine(
        full,
        playback.snapshot,
        PowerMonitor.state
    ) { on, now, power -> on && StageSettings.awake && (now.isPlaying || power.charging) }
        .collect { host.keepScreenOn = it }

    private fun showFull(on: Boolean) {
        back.isEnabled = on
        val type = WindowInsetsCompat.Type.systemBars()
        if (on) bars.hide(type) else bars.show(type)
        ViewCompat.requestApplyInsets(host)
    }

    private fun resolveAnalog(now: PlaybackSnapshot = playback.snapshot.value): AnalogLook? {
        val track = now.currentMediaItem?.toTrack()
        val queue = now.queueInPlayOrder.map { it.mediaItem.mediaId }
        val place = now.currentPlayOrderIndex
        val isMixtape = TapeDeck.inside(queue)?.let { place in it.songs.indices } == true
        return StageSettings.resolveLook(track?.year, isMixtape)
    }

    fun look(look: AnalogLook?) {
        StageSettings.analog = look != null
        if (look != null) {
            StageSettings.look = look
            StageSettings.eraDependent = false
        }
        analog.value = resolveAnalog()
    }

    /** The settings may have changed on another page. */
    fun refresh() {
        analog.value = resolveAnalog()
    }

    fun toggleFull() {
        full.value = !full.value
    }

    fun leave() {
        full.value = false
    }

    @SuppressLint("ClickableViewAccessibility") // the keys on it are what answers
    private fun listen() {
        val touches = GestureDetector(
            activity,
            object : GestureDetector.SimpleOnGestureListener() {
                override fun onDown(event: MotionEvent) = true

                override fun onFling(
                    start: MotionEvent?,
                    end: MotionEvent,
                    speedX: Float,
                    speedY: Float
                ): Boolean {
                    if (abs(speedY) < 2 * abs(speedX)) return false
                    if (full.value) leave() else onSwipe(speedY < 0)
                    return true
                }
            }
        )
        host.setOnTouchListener { _, event ->
            if (event.actionMasked == MotionEvent.ACTION_DOWN) host.stage?.showKeys(true)
            touches.onTouchEvent(event)
            true
        }
    }

    fun release() {
        turning = full.value && activity.isChangingConfigurations
        if (full.value) bars.show(WindowInsetsCompat.Type.systemBars())
        content.removeView(host)
        page.isInvisible = false
    }

    private companion object {
        /** Full screen stays when the phone is turned, which builds the player anew. */
        var turning = false
        const val SECOND_MS = 1_000L
        const val EARLY_MS = 5_000L
        const val SHORTEST_MS = 5_000L
    }
}
