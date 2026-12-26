/*
 * QuickAction.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.content.Context
import android.os.SystemClock
import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.media3.common.HeartRating
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import org.koin.core.component.KoinComponent
import org.koin.core.component.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.util.toTrack
import timber.log.Timber

/** What one tap does, on the Buttons widget, in the pull-down panel and on Discus's icon. */
enum class QuickAction(
    @param:StringRes val title: Int,
    @param:DrawableRes val icon: Int,
    val mix: Mix? = null
) {
    PLAY(R.string.quick_play, R.drawable.widget_ic_play),
    HEART(R.string.widget_heart, R.drawable.widget_ic_heart),
    SHUFFLE_ALL(R.string.quick_shuffle_all, R.drawable.widget_ic_shuffle),
    FAVOURITES(R.string.mix_favourites, R.drawable.quick_star, Mix.FAVOURITES),
    ON_REPEAT(R.string.mix_on_repeat, R.drawable.widget_ic_repeat, Mix.ON_REPEAT),
    REDISCOVER(R.string.mix_rediscover, R.drawable.quick_history, Mix.REDISCOVER),
    NEVER_PLAYED(R.string.mix_never_played, R.drawable.quick_new, Mix.NEVER_PLAYED),
    FROM_PC(R.string.quick_from_pc, R.drawable.quick_pc),
    SLEEP(R.string.sleep_title, R.drawable.quick_moon);

    companion object {
        fun named(name: String?) = entries.find { it.name == name }
    }
}

/** Does a [QuickAction] while Discus itself is not open. */
@Suppress("LongParameterList") // each is one thing an action needs
class QuickActions(
    private val context: Context,
    private val playback: PlaybackRepository,
    private val queue: PlaybackQueueActions,
    private val mixes: Mixes,
    private val radio: RadioStarter,
    private val ratings: RatingManager
) : KoinComponent {
    private val shared: SharedQueue by inject()
    private val replacer: QueueReplacer by inject()

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    /** For who doesn't wait for it, and may be gone before it is done. */
    @Suppress("TooGenericExceptionCaught") // the player may refuse for many reasons
    fun start(action: QuickAction) {
        scope.launch {
            try {
                run(action)
            } catch (error: Exception) {
                Timber.w(error, "Could not do %s", action)
            }
        }
    }

    suspend fun run(action: QuickAction) {
        when (action) {
            QuickAction.PLAY -> playback.togglePlayPause()
            QuickAction.HEART -> heart()
            QuickAction.SHUFFLE_ALL -> play(R.string.radio_failed) { radio.everything() }
            QuickAction.FROM_PC -> continueFromPc()
            QuickAction.SLEEP -> sleep()
            else -> action.mix?.let { mix -> play(mix.empty) { mixes.load(mix, fresh = true) } }
        }
    }

    suspend fun play(@StringRes empty: Int, songs: () -> List<Track>) {
        val tracks = withContext(Dispatchers.IO) { songs() }
        if (tracks.isEmpty()) return tell(empty)
        queue.add(tracks, QueueInsertionMode.CLEAR, autoPlay = true)
    }

    private suspend fun heart() {
        playback.readProgress() // connects, if the player was not up
        val track = playback.snapshot.value.currentMediaItem?.toTrack() ?: return
        ratings.submitRating(
            RatingUpdate(track.id, HeartRating(!track.starred), track = track)
        )
    }

    private suspend fun continueFromPc() {
        val position = playback.readProgress().currentPositionMs
        val song = playback.snapshot.value.currentMediaItem?.toSong()
        shared.look(PhoneQueue(listOfNotNull(song), 0, position))
        val found = withTimeoutOrNull(LOOK_MS) { shared.offer.filterNotNull().first() }
            ?: return tell(R.string.quick_from_pc_none)
        shared.answer(found)
        val start = QueueReplacer.Start(found.tracks, found.index, found.positionMs, play = true)
        replacer.replace(start, context.getString(R.string.queue_your_pc))
    }

    private fun sleep() {
        val timer = SleepTimer.shared
        if (timer.isActive) {
            timer.cancel()
        } else {
            timer.startMinutes(QuickSettings.sleepMinutes, SystemClock.elapsedRealtime())
        }
    }

    private fun tell(@StringRes text: Int) = toast(context.getString(text), context)

    private companion object {
        const val LOOK_MS = 8_000L
    }
}
