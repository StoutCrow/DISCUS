/*
 * TasteButtons.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.view.View
import android.widget.ImageView
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.Taste

/** Like and dislike on the player. A song with a heart has neither, so they go away for it. */
class TasteButtons(
    root: View,
    private val taste: Taste,
    private val owner: LifecycleOwner,
    private val song: () -> Track?
) {
    private val like: ImageView = root.findViewById(R.id.song_like)
    private val dislike: ImageView = root.findViewById(R.id.song_dislike)

    var hidden = false
        set(value) {
            field = value
            show()
        }

    init {
        like.setOnClickListener { press(Mark.LIKE) }
        dislike.setOnClickListener { press(Mark.DISLIKE) }
        owner.lifecycleScope.launch {
            owner.repeatOnLifecycle(Lifecycle.State.STARTED) { taste.book.collect { show() } }
        }
    }

    fun show() {
        val track = song()
        val offered = track != null && !track.starred && !hidden
        listOf(like, dislike).forEach { it.isVisible = offered }
        if (!offered) return
        val mark = taste.book.value.of(track)
        like.setImageResource(
            if (mark == Mark.LIKE) R.drawable.taste_like_full else R.drawable.taste_like
        )
        dislike.setImageResource(
            if (mark == Mark.DISLIKE) R.drawable.taste_dislike_full else R.drawable.taste_dislike
        )
        listOf(Mark.LIKE to like, Mark.DISLIKE to dislike).forEach { (which, button) ->
            button.contentDescription = button.context.getString(label(which, mark))
        }
    }

    private fun press(mark: Mark) {
        val track = song() ?: return
        owner.lifecycleScope.launch(Dispatchers.IO) { taste.toggle(track, mark) }
    }

    companion object {
        /** What pressing [which] does to a song that has the mark [now]. */
        fun label(which: Mark, now: Mark?): Int = when (which) {
            Mark.LIKE -> if (now == which) R.string.taste_unlike else R.string.taste_like
            Mark.DISLIKE -> if (now == which) R.string.taste_undislike else R.string.taste_dislike
        }
    }
}
