/*
 * AirBar.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.annotation.SuppressLint
import android.view.LayoutInflater
import android.view.View
import android.widget.ImageButton
import android.widget.SeekBar
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.fragment.app.Fragment
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.google.android.material.bottomsheet.BottomSheetDialog
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.air.AirPlayer
import org.moire.ultrasonic.util.SongText

/** What plays of radio, podcasts and audiobooks, with its buttons (layout/air_bar.xml). */
class AirBar(private val view: View, private val player: AirPlayer) {
    private val context get() = view.context

    fun follow(owner: LifecycleOwner, onClosed: () -> Unit = {}) {
        fun on(id: Int, action: () -> Unit) =
            view.findViewById<View>(id).setOnClickListener { action() }
        on(R.id.air_play) { player.toggle() }
        on(R.id.air_back) { player.back() }
        on(R.id.air_on) { player.on() }
        on(R.id.air_close) { player.close() }
        on(R.id.air_speed) {
            val now = player.now.value?.speed ?: 1f
            player.setSpeed(SPEEDS.firstOrNull { it > now + SAME } ?: SPEEDS.first())
        }
        val place = view.findViewById<SeekBar>(R.id.air_place)
        place.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(bar: SeekBar, progress: Int, fromUser: Boolean) = Unit
            override fun onStartTrackingTouch(bar: SeekBar) = Unit
            override fun onStopTrackingTouch(bar: SeekBar) {
                player.seekTo(bar.progress * SECOND_MS)
            }
        })
        owner.lifecycleScope.launch {
            owner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                player.now.collectLatest { now ->
                    show(now)
                    if (now == null) onClosed()
                    while (now?.isLong == true) {
                        if (!place.isPressed) {
                            place.max = (player.durationMs / SECOND_MS).toInt()
                            place.progress = (player.positionMs / SECOND_MS).toInt()
                        }
                        delay(SECOND_MS)
                    }
                }
            }
        }
    }

    private fun show(now: AirPlayer.Now?) {
        view.findViewById<View>(R.id.air_bar).isVisible = now != null
        if (now == null) return
        view.findViewById<TextView>(R.id.air_now).text =
            now.episode?.title ?: now.book?.title ?: now.station?.name
        view.findViewById<TextView>(R.id.air_now_details).text = when {
            now.hasFailed -> context.getString(R.string.air_stopped)
            now.isWaiting -> context.getString(R.string.air_waiting)
            else -> now.show?.title ?: now.book?.by ?: now.song.ifEmpty { now.station?.about }
        }
        val goesOn = now.isPlaying || now.isWaiting
        view.findViewById<ImageButton>(R.id.air_play)
            .setImageResource(if (goesOn) R.drawable.media_pause else R.drawable.media_start)
        listOf(R.id.air_place, R.id.air_back, R.id.air_on, R.id.air_speed)
            .forEach { view.findViewById<View>(it).isVisible = now.isLong }
        view.findViewById<TextView>(R.id.air_speed).apply {
            text = "%s\u00D7".format(now.speed.toString().removeSuffix(".0"))
            contentDescription = SongText.line(context.getString(R.string.air_speed), text)
        }
    }

    companion object {
        private val SPEEDS = listOf(0.8f, 1f, 1.2f, 1.5f, 1.8f, 2f)
        private const val SAME = 0.01f
        private const val SECOND_MS = 1000L

        /** The same buttons over [page], until it is closed. */
        @SuppressLint("InflateParams") // a dialog has no parent yet
        fun open(page: Fragment, player: AirPlayer) {
            val sheet = BottomSheetDialog(page.requireContext())
            val view = LayoutInflater.from(sheet.context).inflate(R.layout.air_bar, null)
            sheet.setContentView(view)
            AirBar(view, player).follow(sheet) { sheet.dismiss() }
            sheet.show()
        }
    }
}
