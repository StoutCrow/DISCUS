/*
 * VisualView.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.visual

import android.animation.ValueAnimator
import android.app.ActivityManager
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Color
import android.opengl.GLSurfaceView
import android.os.SystemClock
import android.util.AttributeSet
import android.view.View
import android.view.ViewGroup
import android.widget.RelativeLayout
import androidx.core.content.getSystemService
import androidx.core.graphics.ColorUtils
import androidx.core.graphics.scale
import org.moire.ultrasonic.service.SoundLevels
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.ThemeSettings

private const val COPPER = 0xFFE3A06B.toInt()
private const val LEAST_BRIGHT = 170
private const val LEAST_SEEN = 8
private const val COVER_PX = 512
private const val HALF_PX = 128
private const val WIDE_PX = 32

/** The visuals need OpenGL ES 3. */
fun canVisualize(context: Context): Boolean {
    val manager = context.getSystemService<ActivityManager>() ?: return false
    return manager.deviceConfigurationInfo.reqGlEsVersion >= 0x30000
}

/** What a visual takes from a song: its [cover] and four colours that show on black. */
fun lookOf(cover: Bitmap?, colours: IntArray?): SongLook {
    fun lifted(colour: Int): Int {
        val top = maxOf(Color.red(colour), Color.green(colour), Color.blue(colour))
        fun up(part: Int) = part * LEAST_BRIGHT / top
        return when {
            top >= LEAST_BRIGHT -> colour

            top < LEAST_SEEN -> Color.rgb(LEAST_BRIGHT, LEAST_BRIGHT, LEAST_BRIGHT)

            else -> Color.rgb(
                up(Color.red(colour)),
                up(Color.green(colour)),
                up(Color.blue(colour))
            )
        }
    }

    fun mix(colour: Int, to: Int, part: Float) = ColorUtils.blendARGB(colour, to, part)
    val soft = cover?.let {
        val copy = if (it.config ==
            Bitmap.Config.HARDWARE
        ) {
            it.copy(Bitmap.Config.ARGB_8888, false)
        } else {
            it
        }
        copy.scale(COVER_PX, COVER_PX)
    }
    val found = colours ?: soft?.let(CoverColor::palette)
    val main = lifted(found?.firstOrNull() ?: COPPER)
    val four = if (found != null && found.size > 2) {
        intArrayOf(main, lifted(found[2]), lifted(found[1]), mix(main, Color.WHITE, 0.35f))
    } else {
        intArrayOf(
            main,
            mix(main, Color.WHITE, 0.35f),
            mix(main, Color.BLACK, 0.3f),
            mix(main, Color.WHITE, 0.6f)
        )
    }
    return SongLook(soft, soft?.scale(HALF_PX, HALF_PX)?.scale(WIDE_PX, WIDE_PX), four)
}

/** A visual that asks for its pictures by itself, only while it is [visible] and music plays. */
class VisualView(context: Context, attrs: AttributeSet? = null) : GLSurfaceView(context, attrs) {
    val renderer = VisualRenderer(context.resources)

    var playing = false
        set(value) {
            field = value
            renderer.playing = value
            wake()
        }

    /** On screen, and the battery and the settings let it move. */
    var active = false
        set(value) {
            if (field == value) return
            field = value
            SoundLevels.soundWanted = value
            if (value) {
                onResume()
                wake()
            } else {
                removeCallbacks(step)
                onPause()
            }
        }

    /** How much of the screen's size is drawn. */
    var sharpness = 0.6f
    private var seconds = 0.0
    private var last = 0L
    private val step = Runnable(::draw)

    init {
        setEGLContextClientVersion(3)
        preserveEGLContextOnPause = true
        setRenderer(renderer)
        renderMode = RENDERMODE_WHEN_DIRTY
        onPause()
    }

    fun show(visual: Visual) {
        renderer.wanted = visual
        renderer.reactivity = Reactivity.parse(ThemeSettings.reactivity).gain
        renderer.calm = !ValueAnimator.areAnimatorsEnabled()
        renderer.scale = sharpness
        wake()
    }

    fun setLook(look: SongLook) {
        renderer.look = look
        wake()
    }

    private fun wake() {
        if (!active) return
        renderer.wake()
        removeCallbacks(step)
        post(step)
    }

    private fun draw() {
        val now = SystemClock.uptimeMillis()
        if (playing && last != 0L) seconds += (now - last).coerceAtMost(LONGEST_MS) / 1000.0
        last = now
        renderer.songSeconds = seconds
        requestRender()
        // Paused, and the last sound has left the picture.
        if (renderer.drained && !playing) return
        val wait = when {
            renderer.calm -> CALM_MS
            renderer.halfRate -> HALF_MS
            else -> FULL_MS
        }
        postDelayed(step, wait)
    }

    override fun onDetachedFromWindow() {
        active = false
        super.onDetachedFromWindow()
    }

    private companion object {
        const val FULL_MS = 16L
        const val HALF_MS = 33L
        const val CALM_MS = 50L
        const val LONGEST_MS = 200L
    }
}

/** A visual behind everything on [page], under a veil that keeps the words readable. */
class VisualBehind(private val page: ViewGroup) {
    private val view = VisualView(page.context).apply { sharpness = 0.45f }
    private val veil = View(page.context).apply { setBackgroundColor(VEIL) }

    init {
        fun whole() = RelativeLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.MATCH_PARENT
        )
        page.addView(view, 0, whole())
        page.addView(veil, 1, whole())
    }

    fun show(visual: Visual) = view.show(visual)

    fun setLook(look: SongLook) = view.setLook(look)

    fun setPlaying(on: Boolean) {
        view.playing = on
    }

    fun setActive(on: Boolean) {
        view.active = on
        // Still, it would be a frozen picture: the page's own colours are better.
        view.visibility = if (on) View.VISIBLE else View.INVISIBLE
        veil.visibility = view.visibility
    }

    fun release() {
        view.active = false
        page.removeView(view)
        page.removeView(veil)
    }

    private companion object {
        const val VEIL = 0x8C0C0C0E.toInt()
    }
}
