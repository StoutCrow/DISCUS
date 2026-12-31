/*
 * TvPractice.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.text.format.DateUtils
import androidx.lifecycle.lifecycleScope
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.lyrics.LyricsDelay
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.service.Practice

private const val VOCAL_STEP = 25

/** Sing and practice: the vocals down, another key, one line over and over. */
fun TvScreen.practice(lyrics: () -> LyricsDoc) {
    Practice.open()
    val now = Practice.state.value
    fun again() = practice(lyrics)
    val actions = ArrayList<Pair<String, () -> Unit>>()
    actions += host.getString(R.string.tv_practice_vocals, now.vocals) to {
        val levels = (Practice.ALL downTo 0 step VOCAL_STEP).toList()
        choose(
            R.string.tv_practice_vocals_title,
            levels.map {
                "$it %"
            },
            levels.indexOf(now.vocals)
        ) {
            Practice.setVocals(levels[it])
            again()
        }
    }
    actions += host.getString(R.string.tv_practice_key, keyText(now.key)) to {
        val keys = (Practice.MOST_KEYS downTo -Practice.MOST_KEYS).toList()
        choose(R.string.tv_practice_key_title, keys.map(::keyText), keys.indexOf(now.key)) {
            Practice.moveKey(keys[it] - now.key)
            again()
        }
    }
    actions += text(R.string.tv_practice_line) to { repeatLine(lyrics) }
    now.part?.let { part ->
        val said = "${time(part.fromMs)} \u2013 ${time(part.toMs)}"
        actions += host.getString(R.string.tv_practice_stop, said) to { Practice.repeat(null) }
    }
    actions += text(R.string.tv_practice_end) to { Practice.close() }
    val title = if (Practice.sides.value ==
        false
    ) {
        R.string.tv_practice_mono
    } else {
        R.string.tv_practice
    }
    menu(text(title), actions)
}

private fun TvScreen.repeatLine(lyrics: () -> LyricsDoc) {
    host.lifecycleScope.launch {
        val now = host.playback.readProgress()
        val line = Practice.lineAt(
            lyrics(),
            LyricsDelay.heard(now.currentPositionMs),
            now.durationMs
        )
        if (line == null) say(R.string.tv_practice_no_line) else Practice.repeat(line)
    }
}

private fun TvScreen.choose(title: Int, names: List<String>, at: Int, picked: (Int) -> Unit) {
    MaterialAlertDialogBuilder(host)
        .setTitle(title)
        .setSingleChoiceItems(names.toTypedArray(), at) { dialog, which ->
            dialog.dismiss()
            picked(which)
        }
        .show()
}

private fun keyText(key: Int) = when {
    key > 0 -> "+$key"
    key < 0 -> "\u2212${-key}"
    else -> "0"
}

private fun time(ms: Long) = DateUtils.formatElapsedTime(ms / DateUtils.SECOND_IN_MILLIS)
