/*
 * PracticeBar.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.text.format.DateUtils
import android.view.View
import android.widget.TextView
import androidx.core.view.isVisible
import com.google.android.material.button.MaterialButton
import com.google.android.material.slider.Slider
import java.text.NumberFormat
import kotlin.math.roundToInt
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.lyrics.LyricsDelay
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.model.PlayerViewModel
import org.moire.ultrasonic.service.Practice

/** The controls of [Practice] under the lyrics in the player. */
class PracticeBar(
    private val bar: View,
    private val player: PlayerViewModel,
    private val scope: CoroutineScope,
    private val lyrics: () -> LyricsDoc
) {
    private val vocals: Slider = bar.findViewById(R.id.practice_vocals)
    private val keyText: TextView = bar.findViewById(R.id.practice_key)
    private val speedText: TextView = bar.findViewById(R.id.practice_speed)
    private val says: TextView = bar.findViewById(R.id.practice_says)
    private val mark: MaterialButton = bar.findViewById(R.id.practice_mark)
    private val more: View = bar.findViewById(R.id.practice_more)
    private val stop: View = bar.findViewById(R.id.practice_stop)

    /** "Start here" was pressed, and the end is still to come. */
    private var startMs: Long? = null

    init {
        vocals.addOnChangeListener { _, value, fromUser ->
            if (fromUser) Practice.setVocals(value.roundToInt())
        }
        on(R.id.practice_close) { Practice.close() }
        on(R.id.practice_key_down) { Practice.moveKey(-1) }
        on(R.id.practice_key_up) { Practice.moveKey(1) }
        on(R.id.practice_slower) { moveSpeed(-SPEED_STEP) }
        on(R.id.practice_faster) { moveSpeed(SPEED_STEP) }
        on(R.id.practice_line) { repeatLine() }
        on(R.id.practice_more) { addLine() }
        on(R.id.practice_mark) { markHere() }
        on(R.id.practice_stop) {
            startMs = null
            Practice.repeat(null)
            show(Practice.state.value, Practice.sides.value)
        }
    }

    private fun on(id: Int, action: () -> Unit) =
        bar.findViewById<View>(id).setOnClickListener { action() }

    private fun moveSpeed(by: Int) {
        val percent = (player.uiState.value.speed * PERCENT).roundToInt() + by
        player.setSpeed(percent.coerceIn(SLOWEST, FASTEST) / PERCENT)
    }

    private fun repeatLine() = scope.launch {
        val now = player.readProgress()
        val line = Practice.lineAt(
            lyrics(),
            LyricsDelay.heard(now.currentPositionMs),
            now.durationMs
        )
        if (line == null) say(R.string.practice_no_line) else start(line)
    }

    private fun addLine() = scope.launch {
        val part = Practice.state.value.part ?: return@launch
        val duration = player.readProgress().durationMs
        // Just past the end, or it would be the same line.
        val line = Practice.lineAt(lyrics(), part.toMs, duration)
        val longer = line?.let { Practice.fit(part.fromMs, it.toMs, duration) }
        if (longer == null || longer == part) say(R.string.practice_no_more) else start(longer)
    }

    private fun markHere() = scope.launch {
        val now = player.readProgress()
        val start = startMs
        if (start == null) {
            startMs = now.currentPositionMs
            Practice.repeat(null)
            show(Practice.state.value, Practice.sides.value)
            return@launch
        }
        val part = Practice.fit(start, now.currentPositionMs, now.durationMs)
        if (part == null) say(R.string.practice_end_first) else start(part)
    }

    private fun start(part: Practice.Part) {
        startMs = null
        Practice.repeat(part)
    }

    private fun say(text: Int) = says.setText(text)

    suspend fun follow() {
        val speeds = player.uiState.map { it.speed }.distinctUntilChanged()
        combine(Practice.state, Practice.sides, speeds) { state, sides, speed ->
            Triple(state, sides, speed)
        }.collect { (state, sides, speed) ->
            // There is no room for the word that the dialog has for it.
            speedText.text = bar.context
                .getString(R.string.speed_times, NumberFormat.getInstance().format(speed))
            show(state, sides)
        }
    }

    private fun show(state: Practice.State, sides: Boolean?) {
        bar.isVisible = state.on
        // The words have to stay readable with no hand on the phone.
        bar.keepScreenOn = state.on
        if (!state.on) startMs = null
        if (vocals.value.roundToInt() != state.vocals) vocals.value = state.vocals.toFloat()
        keyText.text = when {
            state.key == 0 -> "0"
            state.key > 0 -> "+${state.key}"
            else -> "\u2212${-state.key}"
        }
        val start = startMs
        mark.setText(if (start == null) R.string.practice_start else R.string.practice_end)
        more.isVisible = state.part != null
        stop.isVisible = state.part != null || start != null
        says.text = when {
            start != null -> bar.context.getString(R.string.practice_started, time(start))

            state.part != null -> bar.context.getString(
                R.string.practice_repeats,
                time(state.part.fromMs),
                time(state.part.toMs)
            )

            sides == false && state.vocals < Practice.ALL ->
                bar.context.getString(R.string.practice_mono)

            else -> bar.context.getString(R.string.practice_explained)
        }
    }

    private fun time(ms: Long) = DateUtils.formatElapsedTime(ms / DateUtils.SECOND_IN_MILLIS)

    private companion object {
        const val SPEED_STEP = 5
        const val SLOWEST = 50
        const val FASTEST = 200
        const val PERCENT = 100f
    }
}
