/*
 * LyricsDelaySheet.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.content.Context
import android.view.LayoutInflater
import android.view.View
import android.widget.TextView
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.slider.Slider
import org.moire.ultrasonic.R
import org.moire.ultrasonic.audiofx.SoundOutput
import org.moire.ultrasonic.lyrics.LyricsDelay

/** Sets [LyricsDelay] for the speaker in use, with the lyrics in sight above it. */
object LyricsDelaySheet {
    fun show(context: Context, onClosed: () -> Unit = {}) {
        val output = SoundOutput.current(context)
        val root = LayoutInflater.from(context).inflate(R.layout.lyrics_delay, null)
        val value = root.findViewById<TextView>(R.id.lyrics_delay_value)
        val slider = root.findViewById<Slider>(R.id.lyrics_delay_slider)
        root.findViewById<TextView>(R.id.lyrics_delay_output).text = output.title(context)
        slider.valueFrom = -LyricsDelay.MOST_MS.toFloat()
        slider.valueTo = LyricsDelay.MOST_MS.toFloat()
        slider.stepSize = LyricsDelay.STEP_MS.toFloat()
        slider.setLabelFormatter { LyricsDelay.text(context, it.toInt()) }
        val saved = LyricsDelay.of(output)
        slider.value = (saved - saved % LyricsDelay.STEP_MS).toFloat()
        value.text = LyricsDelay.text(context, saved)
        slider.addOnChangeListener { _, to, _ ->
            LyricsDelay.set(output, to.toInt())
            value.text = LyricsDelay.text(context, to.toInt())
        }
        fun step(id: Int, by: Int) = root.findViewById<View>(id).setOnClickListener {
            slider.value = (slider.value + by).coerceIn(slider.valueFrom, slider.valueTo)
        }
        step(R.id.lyrics_delay_minus, -LyricsDelay.STEP_MS)
        step(R.id.lyrics_delay_plus, LyricsDelay.STEP_MS)
        BottomSheetDialog(context).apply {
            setContentView(root)
            // The lyrics behind it stay as bright as they are.
            window?.setDimAmount(0f)
            setOnDismissListener { onClosed() }
            show()
        }
    }
}
