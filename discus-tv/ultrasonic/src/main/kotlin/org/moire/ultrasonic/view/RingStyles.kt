/*
 * RingStyles.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.graphics.Canvas
import android.graphics.Paint
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.roundToInt
import kotlin.math.sin
import kotlin.random.Random
import org.moire.ultrasonic.service.SoundLevels

/** How the visualizer looks; the keys are the values of its setting. */
enum class RingStyle(val key: String, val create: (Float) -> RingArt) {
    BARS("bars", ::RingBars),
    PIXELS("pixels", ::RingPixels),
    WAVES("waves", ::RingWaves),
    PARTICLES("particles", ::RingParticles);

    companion object {
        fun parse(key: String?): RingStyle = entries.firstOrNull { it.key == key } ?: BARS
    }
}

/** Where and how strongly to draw: around the record, from [from] over at most [room]. */
class RingFrame(val levels: FloatArray) {
    var x = 0f
    var y = 0f
    var from = 0f
    var room = 0f

    /** 0 to 1: it grows out of the record and goes back into it. */
    var strength = 0f

    /** Milliseconds since the last frame. */
    var passed = 0L
}

/** One look of the visualizer. It draws lines or points in one go: weak phones need that. */
interface RingArt {
    fun draw(canvas: Canvas, frame: RingFrame, paint: Paint)
}

/** How much of the way is done after [passed] ms when it takes about [time]. */
internal fun part(passed: Long, time: Float) = 1 - exp(-passed / time)

/** The directions around the record: deep sounds at the bottom, the same on both sides. */
private object Spokes {
    const val COUNT = 2 * SoundLevels.BANDS
    const val HALF_STEP = 0.5f
    val across = FloatArray(COUNT) { sin(angle(it)).toFloat() }
    val down = FloatArray(COUNT) { cos(angle(it)).toFloat() }

    /** From the bottom up on the right, then down again on the left. */
    private fun angle(spoke: Int) = PI / SoundLevels.BANDS * (spoke + HALF_STEP)

    fun band(spoke: Int) = if (spoke < SoundLevels.BANDS) spoke else COUNT - 1 - spoke
}

private const val X_AND_Y = 2
private const val LINE = 4

private fun FloatArray.point(at: Int, frame: RingFrame, spoke: Int, away: Float) {
    this[at] = frame.x + Spokes.across[spoke] * away
    this[at + 1] = frame.y + Spokes.down[spoke] * away
}

/** Bars that grow with the sound. */
private class RingBars(private val density: Float) : RingArt {
    private val lines = FloatArray(Spokes.COUNT * LINE)

    override fun draw(canvas: Canvas, frame: RingFrame, paint: Paint) {
        paint.strokeWidth = WIDTH_DP * density
        val rest = REST_DP * density
        for (spoke in 0 until Spokes.COUNT) {
            val length = rest + frame.room * frame.strength * frame.levels[Spokes.band(spoke)]
            lines.point(spoke * LINE, frame, spoke, frame.from)
            lines.point(spoke * LINE + X_AND_Y, frame, spoke, frame.from + length)
        }
        canvas.drawLines(lines, paint)
    }

    private companion object {
        const val WIDTH_DP = 3
        const val REST_DP = 2
    }
}

/** Rows of small squares that light up, like an old display. */
private class RingPixels(private val density: Float) : RingArt {
    private val points = FloatArray(Spokes.COUNT * ROWS * X_AND_Y)

    override fun draw(canvas: Canvas, frame: RingFrame, paint: Paint) {
        paint.strokeWidth = SIZE_DP * density
        val step = frame.room / ROWS
        var used = 0
        for (spoke in 0 until Spokes.COUNT) {
            val level = frame.strength * frame.levels[Spokes.band(spoke)]
            val lit = (level * ROWS).roundToInt().coerceIn(1, ROWS)
            for (row in 0 until lit) {
                points.point(used, frame, spoke, frame.from + step * (row + 1))
                used += X_AND_Y
            }
        }
        canvas.drawPoints(points, 0, used, paint)
    }

    private companion object {
        const val ROWS = 4
        const val SIZE_DP = 3
    }
}

/**
 * Closed lines behind each other; the outer ones follow the inner ones a little later. Each
 * band is mixed with its neighbours, so that the lines swing instead of making corners.
 */
private class RingWaves(private val density: Float) : RingArt {
    private val soft = FloatArray(SoundLevels.BANDS)
    private val late = Array(LINES) { FloatArray(SoundLevels.BANDS) }
    private val across = FloatArray(POINTS) { sin(TURN * it / POINTS).toFloat() }
    private val down = FloatArray(POINTS) { cos(TURN * it / POINTS).toFloat() }
    private val lines = FloatArray(POINTS * LINES * LINE)

    override fun draw(canvas: Canvas, frame: RingFrame, paint: Paint) {
        paint.strokeWidth = WIDTH_DP * density
        soften(frame.levels)
        var source = soft
        late.forEachIndexed { i, own ->
            val share = part(frame.passed, LATE_MS * i + 1)
            for (band in own.indices) own[band] += (source[band] - own[band]) * share
            source = own
            val start = frame.from + i * frame.room * GAP
            val room = frame.room * (1 - (LINES - 1) * GAP) * frame.strength
            for (point in 0 until POINTS) {
                val away = start + room * between(own, point)
                val x = frame.x + across[point] * away
                val y = frame.y + down[point] * away
                // The end of one piece is the start of the next.
                lines.put((i * POINTS + point) * LINE, x, y)
                lines.put((i * POINTS + (point + POINTS - 1) % POINTS) * LINE + X_AND_Y, x, y)
            }
        }
        canvas.drawLines(lines, paint)
    }

    private fun soften(levels: FloatArray) {
        for (band in soft.indices) {
            val before = levels[(band - 1).coerceAtLeast(0)]
            val after = levels[(band + 1).coerceAtMost(levels.lastIndex)]
            soft[band] = (before + 2 * levels[band] + after) / NEIGHBOURS
        }
    }

    /** The level at [point], eased from one spoke to the next. */
    private fun between(levels: FloatArray, point: Int): Float {
        val place = point.toFloat() / POINTS * Spokes.COUNT + Spokes.COUNT - Spokes.HALF_STEP
        val spoke = place.toInt()
        val share = (1 - cos(PI * (place - spoke))).toFloat() / 2
        val here = levels[Spokes.band(spoke % Spokes.COUNT)]
        return here + (levels[Spokes.band((spoke + 1) % Spokes.COUNT)] - here) * share
    }

    private fun FloatArray.put(at: Int, x: Float, y: Float) {
        this[at] = x
        this[at + 1] = y
    }

    private companion object {
        const val LINES = 3
        const val POINTS = 160
        const val TURN = 2 * PI
        const val NEIGHBOURS = 4
        const val WIDTH_DP = 1.5f
        const val GAP = 0.2f
        const val LATE_MS = 60f
    }
}

/** Dots that fly away from the record; loud sounds send them faster and brighter. */
private class RingParticles(private val density: Float) : RingArt {
    private val random = Random(0)
    private val spokes = IntArray(DOTS) { random.nextInt(Spokes.COUNT) }
    private val way = FloatArray(DOTS) { random.nextFloat() }
    private val bright = FloatArray(DOTS)
    private val points = FloatArray(DOTS * X_AND_Y)

    override fun draw(canvas: Canvas, frame: RingFrame, paint: Paint) {
        val alpha = paint.alpha
        paint.strokeWidth = SIZE_DP * density
        paint.strokeCap = Paint.Cap.ROUND
        for (dot in 0 until DOTS) move(dot, frame)
        // One draw for each brightness, not for each dot.
        for (shade in 1..SHADES) {
            var used = 0
            for (dot in 0 until DOTS) {
                val light = bright[dot] * (1 - way[dot]) * SHADES
                if (light <= shade - 1 || light > shade) continue
                points.point(used, frame, spokes[dot], frame.from + frame.room * way[dot])
                used += X_AND_Y
            }
            paint.alpha = alpha * shade / SHADES
            canvas.drawPoints(points, 0, used, paint)
        }
        paint.alpha = alpha
    }

    private fun move(dot: Int, frame: RingFrame) {
        val level = frame.levels[Spokes.band(spokes[dot])]
        way[dot] += frame.passed / LIFE_MS * (SLOWEST + level)
        if (way[dot] < 1) return
        way[dot] = 0f
        spokes[dot] = random.nextInt(Spokes.COUNT)
        val loud = frame.levels[Spokes.band(spokes[dot])]
        bright[dot] = (DIMMEST + loud).coerceAtMost(1f)
    }

    private companion object {
        const val DOTS = 96
        const val SHADES = 4
        const val SIZE_DP = 4
        const val LIFE_MS = 900f
        const val SLOWEST = 0.3f
        const val DIMMEST = 0.6f
    }
}
