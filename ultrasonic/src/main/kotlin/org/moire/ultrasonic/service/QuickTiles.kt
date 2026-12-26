/*
 * QuickTiles.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.graphics.drawable.Icon
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider
import org.moire.ultrasonic.provider.WidgetState
import org.moire.ultrasonic.util.StringIntSetting
import org.moire.ultrasonic.util.StringSetting

/** What the pull-down buttons do. */
object QuickSettings {
    private const val SLEEP_MIN = 30
    private var mixKey by StringSetting("quick_mix", QuickAction.FAVOURITES.name)
    var sleepMinutes by StringIntSetting("quick_sleep", SLEEP_MIN)

    /** What the mix button starts. */
    val mix: QuickAction get() = QuickAction.named(mixKey) ?: QuickAction.FAVOURITES
}

/** A button in the panel that is pulled down from the top. It follows only while it is seen. */
abstract class QuickTile : TileService() {
    private val actions: QuickActions by inject()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var following: Job? = null

    protected class Look(val label: String, val details: String?, val on: Boolean, val icon: Int)

    protected abstract val action: QuickAction

    protected abstract fun look(now: WidgetState, sleep: SleepState): Look

    override fun onStartListening() {
        val states: Flow<Look> =
            combine(UltrasonicAppWidgetProvider.states, SleepTimer.shared.state, ::look)
        following?.cancel()
        following = scope.launch { states.collect(::show) }
    }

    override fun onStopListening() {
        following?.cancel()
    }

    override fun onDestroy() {
        scope.cancel()
        super.onDestroy()
    }

    override fun onClick() {
        actions.start(action)
    }

    private fun show(look: Look) {
        val tile = qsTile ?: return
        tile.icon = Icon.createWithResource(this, look.icon)
        tile.state = if (look.on) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            tile.label = look.label
            tile.subtitle = look.details
        } else {
            tile.label = look.details ?: look.label
        }
        tile.updateTile()
    }
}

class PlayTile : QuickTile() {
    override val action = QuickAction.PLAY

    override fun look(now: WidgetState, sleep: SleepState) = Look(
        getString(R.string.common_appname),
        now.track?.title,
        now.playing,
        if (now.playing) R.drawable.widget_ic_pause else R.drawable.widget_ic_play
    )
}

class HeartTile : QuickTile() {
    override val action = QuickAction.HEART

    override fun look(now: WidgetState, sleep: SleepState) = Look(
        getString(R.string.widget_heart),
        now.track?.title,
        now.hearted,
        if (now.hearted) R.drawable.widget_ic_heart_full else R.drawable.widget_ic_heart
    )
}

class MixTile : QuickTile() {
    override val action get() = QuickSettings.mix

    override fun look(now: WidgetState, sleep: SleepState) =
        Look(getString(action.title), null, on = false, action.icon)
}

class SleepTile : QuickTile() {
    override val action = QuickAction.SLEEP

    override fun look(now: WidgetState, sleep: SleepState) = Look(
        getString(R.string.sleep_title),
        when (sleep.mode) {
            SleepTimer.Mode.OFF -> getString(R.string.sleep_minutes, QuickSettings.sleepMinutes)
            SleepTimer.Mode.MINUTES -> SleepTimer.format(sleep.remainingMs)
            SleepTimer.Mode.END_OF_TRACK -> getString(R.string.lock_sleep_song)
        },
        sleep.mode != SleepTimer.Mode.OFF,
        QuickAction.SLEEP.icon
    )
}
