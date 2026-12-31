/*
 * ComplexPlayer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.annotation.SuppressLint
import android.content.res.ColorStateList
import android.graphics.Typeface
import android.graphics.drawable.Drawable
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.widget.LinearLayout
import android.widget.SeekBar
import android.widget.TextView
import androidx.core.view.isVisible
import com.google.android.material.R as MaterialR
import com.google.android.material.button.MaterialButton
import com.google.android.material.color.MaterialColors
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.CoverColour
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.ThemeSettings

/**
 * What Complex mode adds to the player, after Monochrome: records that turn, a round play button
 * in the cover's colour, the format as a badge, the next song and the song's waveform. Simple
 * mode does not create it.
 */
class ComplexPlayer(
    private val root: View,
    covers: CoverPager,
    private val loadCover: (CoverView, Track) -> Unit
) {
    val spin = DiscSpin(spinDownMs = SPIN_DOWN_MS, front = covers::front)

    private val ring: SoundRing? =
        root.findViewById<SoundRing>(R.id.player_sound_ring)?.takeIf { ThemeSettings.visualizer }
    private var lyricsShown = false

    /** The play button's colour. */
    var fill = 0
        private set

    private val coversView: View = root.findViewById(R.id.current_playing_covers)
    private val density = root.resources.displayMetrics.density
    private val buttons = listOf<MaterialButton>(
        root.findViewById(R.id.button_start),
        root.findViewById(R.id.button_pause)
    )
    private val progress: SeekBar = root.findViewById(R.id.current_playing_progress_bar)
    private val plainBar: Drawable = progress.progressDrawable

    // Landscape has no room for it.
    private val upNext: View? = root.findViewById(R.id.player_up_next)
    private var next: Track? = null
    private var queueShown = false
    private var nextCover: Runnable? = null

    init {
        covers.discs = true
        ring?.isVisible = true
        ring?.setStyle(RingStyle.parse(ThemeSettings.visualizerStyle))
        root.findViewById<MaterialButton>(R.id.button_previous)
            .setIconResource(R.drawable.player_skip_previous)
        root.findViewById<MaterialButton>(R.id.button_next)
            .setIconResource(R.drawable.player_skip_next)
        buttons.forEach(::makeRound)
        root.findViewById<TextView>(R.id.current_playing_bitrate_format).apply {
            setBackgroundResource(R.drawable.player_badge)
            setTypeface(typeface, Typeface.BOLD)
            val side = (BADGE_PAD_DP * density).toInt()
            // The background brought its own padding.
            setPadding(side, 0, side, 0)
        }
        setColour(null)
    }

    private fun makeRound(button: MaterialButton) {
        val size = (BUTTON_DP * density).toInt()
        val gap = (BUTTON_GAP_DP * density).toInt()
        button.layoutParams = LinearLayout.LayoutParams(size, size).apply {
            gravity = Gravity.CENTER_VERTICAL
            setMargins(gap, 0, gap, 0)
        }
        button.cornerRadius = size / 2
        button.iconSize = (ICON_DP * density).toInt()
    }

    fun setPlaying(on: Boolean) {
        spin.playing = on
        ring?.playing = on
    }

    fun setVisible(on: Boolean) {
        spin.visible = on
        ring?.visible = on
    }

    /** Whether the battery and the settings let it move. */
    fun setAllowed(on: Boolean) {
        spin.allowed = on
        ring?.allowed = on
    }

    /** [settled]: no finger moves the covers. */
    fun onCovers(settled: Boolean) {
        ring?.settled = settled
        if (settled) coversView.post(spin::update)
    }

    /** [cover]: the cover's main colour, or null for the theme's own look. */
    fun setColour(cover: Int?) = setColours(cover?.let { intArrayOf(it) })

    /** [colours]: the cover's palette from [CoverColor.palette], or null for the theme's look. */
    fun setColours(colours: IntArray?) {
        val main = colours?.firstOrNull()
        fill = main?.let(CoverColor::bright)
            ?: MaterialColors.getColor(root, MaterialR.attr.colorOnSurface)
        ring?.setPalette(CoverColor.visualizerPalette(colours, fill))
        buttons.forEach {
            it.backgroundTintList = ColorStateList.valueOf(fill)
            it.iconTint = ColorStateList.valueOf(CoverColour.ICON_DARK)
        }
    }

    /** The lyrics lie on the page itself: neither a card nor the record is behind them. */
    fun setLyrics(on: Boolean) {
        spin.covered = on
        lyricsShown = on
        ring?.covered = on || queueShown
        root.findViewById<View>(R.id.player_lyrics)?.background = null
        coversView.alpha = if (on) 0f else 1f
    }

    fun setNext(track: Track?) {
        if (track?.id != next?.id && track != null) {
            root.findViewById<TextView>(R.id.up_next_song)?.text =
                SongText.line(track.title, SongText.artists(track.artist))
            root.findViewById<CoverView>(R.id.up_next_cover)?.let {
                // After the covers have glided to the new song.
                it.removeCallbacks(nextCover)
                it.setFallbackCover(track.album, track.artist, track.title)
                nextCover = Runnable { loadCover(it, track) }
                it.postDelayed(nextCover, if (next == null) 0 else NEXT_COVER_MS)
            }
        }
        next = track
        upNext?.isVisible = next != null && !queueShown
    }

    /** The queue shows the next song itself. */
    fun setQueueShown(shown: Boolean) {
        queueShown = shown
        ring?.covered = shown || lyricsShown
        setNext(next)
    }

    /** A tap opens the queue; [onTouch] hears swipes that start on the card. */
    @SuppressLint("ClickableViewAccessibility") // taps still arrive as clicks
    fun onNextTap(onTouch: (MotionEvent) -> Boolean, action: () -> Unit) {
        upNext?.setOnClickListener { action() }
        upNext?.setOnTouchListener { _, event -> onTouch(event) }
    }

    /** The song's waveform as the progress bar, or the plain bar without one. */
    fun setWaveform(peaks: FloatArray?) {
        val bar = if (peaks == null) {
            plainBar
        } else {
            WaveformDrawable(
                peaks,
                WAVE_DP * density,
                root.context.getColorStateList(R.color.player_wave_rest).defaultColor,
                density
            ).asProgress()
        }
        if (bar !== progress.progressDrawable) progress.progressDrawable = bar
    }

    private companion object {
        const val SPIN_DOWN_MS = 750L
        const val BUTTON_DP = 68
        const val BUTTON_GAP_DP = 8
        const val ICON_DP = 40
        const val WAVE_DP = 30
        const val NEXT_COVER_MS = 500L
        const val BADGE_PAD_DP = 8
    }
}
