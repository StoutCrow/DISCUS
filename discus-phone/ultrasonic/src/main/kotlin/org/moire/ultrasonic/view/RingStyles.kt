/*
 * RingStyles.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import androidx.core.graphics.ColorUtils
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
    PARTICLES("particles", ::RingParticles),
    ORBIT("orbit", ::RingOrbit);

    companion object {
        fun parse(key: String?): RingStyle = entries.firstOrNull { it.key == key } ?: BARS
    }
}

/** Where and how strongly to draw: around the record, from [from] over at most [room]. */
class RingFrame(
    val levels: FloatArray,
    val peaks: FloatArray = FloatArray(levels.size)
) {
    var x = 0f
    var y = 0f
    var from = 0f
    var room = 0f

    /** 0 to 1: it grows out of the record and goes back into it. */
    var strength = 0f

    /** Milliseconds since the last frame. */
    var passed = 0L

    /** Smoothed zone energies and beat-onset pulse, each 0 to 1. */
    var bass = 0f
    var mid = 0f
    var treble = 0f
    var beat = 0f

    /** Harmonious album-art colours for this frame. */
    var primaryColour = 0
    var secondaryColour = 0
    var highlightColour = 0
}

/** One look of the visualizer. It draws lines or points in batches: weak phones need that. */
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

/**
 * Crisp radial bars with album-art radial gradient harmony, beat-driven inner breathing,
 * and floating peak-hold caps.
 */
private class RingBars(private val density: Float) : RingArt {
    private val lines = FloatArray(Spokes.COUNT * LINE)
    private val peakPoints = FloatArray(Spokes.COUNT * X_AND_Y)

    private var cachedShader: RadialGradient? = null
    private var lastX = Float.NaN
    private var lastY = Float.NaN
    private var lastOuter = Float.NaN
    private var lastPrimary = 0
    private var lastSecondary = 0
    private var lastHighlight = 0
    private val gradientColours = IntArray(3)
    private val gradientStops = floatArrayOf(0f, 0.5f, 1f)

    override fun draw(canvas: Canvas, frame: RingFrame, paint: Paint) {
        val alpha = paint.alpha
        val beatPulse = frame.beat * BEAT_PULSE_DP * density
        val baseFrom = frame.from + beatPulse
        val available = (frame.room - beatPulse).coerceAtLeast(1f)
        val rest = REST_DP * density

        for (spoke in 0 until Spokes.COUNT) {
            val band = Spokes.band(spoke)
            val level = (frame.levels[band] + frame.beat * BEAT_BOOST).coerceAtMost(1f)
            val length = rest + (available - rest) * frame.strength * level
            lines.point(spoke * LINE, frame, spoke, baseFrom)
            lines.point(spoke * LINE + X_AND_Y, frame, spoke, baseFrom + length)

            val peakLevel = frame.peaks[band].coerceAtLeast(level)
            val peakAway = baseFrom + rest + (available - rest) * frame.strength * peakLevel +
                PEAK_GAP_DP * density
            peakPoints.point(spoke * X_AND_Y, frame, spoke, peakAway)
        }

        paint.strokeCap = Paint.Cap.BUTT
        paint.strokeWidth = WIDTH_DP * density
        paint.shader = shaderFor(frame, baseFrom, baseFrom + available)
        canvas.drawLines(lines, paint)
        paint.shader = null

        paint.color = frame.highlightColour
        paint.alpha = (alpha * PEAK_ALPHA).toInt()
        paint.strokeWidth = PEAK_SIZE_DP * density
        canvas.drawPoints(peakPoints, paint)

        paint.color = frame.primaryColour
        paint.alpha = alpha
    }

    private fun shaderFor(frame: RingFrame, inner: Float, outer: Float): RadialGradient? {
        if (outer <= 0f || frame.primaryColour == 0) return null
        if (
            cachedShader == null ||
            lastX != frame.x ||
            lastY != frame.y ||
            lastOuter != outer ||
            lastPrimary != frame.primaryColour ||
            lastSecondary != frame.secondaryColour ||
            lastHighlight != frame.highlightColour
        ) {
            lastX = frame.x
            lastY = frame.y
            lastOuter = outer
            lastPrimary = frame.primaryColour
            lastSecondary = frame.secondaryColour
            lastHighlight = frame.highlightColour
            val innerStop = (inner / outer).coerceIn(0f, 0.9f)
            gradientColours[0] = frame.primaryColour
            gradientColours[1] = frame.secondaryColour
            gradientColours[2] = frame.highlightColour
            gradientStops[0] = innerStop
            gradientStops[1] = innerStop + (1f - innerStop) * 0.55f
            gradientStops[2] = 1f
            cachedShader = RadialGradient(
                frame.x,
                frame.y,
                outer,
                gradientColours,
                gradientStops,
                Shader.TileMode.CLAMP
            )
        }
        return cachedShader
    }

    private companion object {
        const val WIDTH_DP = 2.8f
        const val REST_DP = 2f
        const val BEAT_PULSE_DP = 2.5f
        const val BEAT_BOOST = 0.08f
        const val PEAK_GAP_DP = 1.5f
        const val PEAK_SIZE_DP = 2.2f
        const val PEAK_ALPHA = 0.92f
    }
}

/**
 * 6-row LED matrix with 3-tier album-art colour harmony and floating peak-hold LEDs.
 */
private class RingPixels(private val density: Float) : RingArt {
    private val tier0 = FloatArray(Spokes.COUNT * 2 * X_AND_Y)
    private val tier1 = FloatArray(Spokes.COUNT * 2 * X_AND_Y)
    private val tier2 = FloatArray(Spokes.COUNT * 3 * X_AND_Y)

    override fun draw(canvas: Canvas, frame: RingFrame, paint: Paint) {
        val alpha = paint.alpha
        paint.strokeCap = Paint.Cap.BUTT
        paint.strokeWidth = SIZE_DP * density
        val step = frame.room / ROWS
        var used0 = 0
        var used1 = 0
        var used2 = 0

        for (spoke in 0 until Spokes.COUNT) {
            val band = Spokes.band(spoke)
            val level = frame.strength * frame.levels[band]
            val lit = (level * ROWS).roundToInt().coerceIn(1, ROWS)
            for (row in 0 until lit) {
                val away = frame.from + step * (row + 0.6f)
                when {
                    row < 2 -> {
                        tier0.point(used0, frame, spoke, away)
                        used0 += X_AND_Y
                    }
                    row < 4 -> {
                        tier1.point(used1, frame, spoke, away)
                        used1 += X_AND_Y
                    }
                    else -> {
                        tier2.point(used2, frame, spoke, away)
                        used2 += X_AND_Y
                    }
                }
            }
            val peakRow = (frame.strength * frame.peaks[band] * ROWS).roundToInt()
                .coerceIn(0, ROWS - 1)
            if (peakRow >= lit) {
                tier2.point(used2, frame, spoke, frame.from + step * (peakRow + 0.6f))
                used2 += X_AND_Y
            }
        }

        paint.color = frame.primaryColour
        paint.alpha = alpha
        if (used0 > 0) canvas.drawPoints(tier0, 0, used0, paint)

        paint.color = frame.secondaryColour
        paint.alpha = alpha
        if (used1 > 0) canvas.drawPoints(tier1, 0, used1, paint)

        paint.color = frame.highlightColour
        paint.alpha = (alpha * (0.85f + 0.15f * frame.beat)).toInt().coerceAtMost(255)
        if (used2 > 0) canvas.drawPoints(tier2, 0, used2, paint)

        paint.color = frame.primaryColour
        paint.alpha = alpha
    }

    private companion object {
        const val ROWS = 6
        const val SIZE_DP = 2.5f
    }
}

/**
 * Three harmonic ribbon waves with album-art colour layering, smooth phase drift,
 * and beat-reactive amplitude.
 */
private class RingWaves(private val density: Float) : RingArt {
    private val soft = FloatArray(SoundLevels.BANDS)
    private val late = Array(LINES) { FloatArray(SoundLevels.BANDS) }
    private val across = FloatArray(POINTS) { sin(TURN * it / POINTS).toFloat() }
    private val down = FloatArray(POINTS) { cos(TURN * it / POINTS).toFloat() }
    private val lines = FloatArray(POINTS * LINE)
    private var phase = 0f

    override fun draw(canvas: Canvas, frame: RingFrame, paint: Paint) {
        val alpha = paint.alpha
        paint.strokeCap = Paint.Cap.ROUND
        soften(frame.levels)
        phase = (phase + frame.passed * (BASE_DRIFT + TREBLE_DRIFT * frame.treble)) % TURN_F

        var source = soft
        late.forEachIndexed { i, own ->
            val share = part(frame.passed, LATE_MS * i + 1)
            for (band in own.indices) own[band] += (source[band] - own[band]) * share
            source = own

            val start = frame.from + i * frame.room * GAP
            val room = frame.room * (1 - (LINES - 1) * GAP) * frame.strength *
                (1f + frame.beat * BEAT_EXPAND)
            val waveColour = when (i) {
                0 -> frame.highlightColour
                1 -> frame.secondaryColour
                else -> frame.primaryColour
            }
            val layerAlpha = when (i) {
                0 -> alpha
                1 -> (alpha * 0.85f).toInt()
                else -> (alpha * 0.65f).toInt()
            }
            paint.color = waveColour
            paint.alpha = layerAlpha
            paint.strokeWidth = (WIDTH_DP - i * WIDTH_STEP_DP) * density

            for (point in 0 until POINTS) {
                val ripple = RIPPLE_DP * density * frame.strength * frame.beat *
                    sin(phase * (i + 1) + point * RIPPLE_FREQ)
                val away = start + room * between(own, point) + ripple
                val x = frame.x + across[point] * away
                val y = frame.y + down[point] * away
                lines.put(point * LINE, x, y)
                lines.put(((point + POINTS - 1) % POINTS) * LINE + X_AND_Y, x, y)
            }
            canvas.drawLines(lines, paint)
        }

        paint.color = frame.primaryColour
        paint.alpha = alpha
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
        const val POINTS = 128
        const val TURN = 2 * PI
        const val TURN_F = (2 * PI).toFloat()
        const val NEIGHBOURS = 4
        const val WIDTH_DP = 1.9f
        const val WIDTH_STEP_DP = 0.3f
        const val GAP = 0.18f
        const val LATE_MS = 50f
        const val BEAT_EXPAND = 0.14f
        const val BASE_DRIFT = 0.0004f
        const val TREBLE_DRIFT = 0.0012f
        const val RIPPLE_DP = 1.2f
        const val RIPPLE_FREQ = 0.2f
    }
}

/**
 * Beat-accelerated particles radiating from the record, coloured by frequency zone
 * (bass = primary, mid = secondary, treble/burst = highlight).
 */
private class RingParticles(private val density: Float) : RingArt {
    private val random = Random(0)
    private val spokes = IntArray(DOTS) { random.nextInt(Spokes.COUNT) }
    private val way = FloatArray(DOTS) { random.nextFloat() }
    private val bright = FloatArray(DOTS)
    private val bassPoints = FloatArray(DOTS * X_AND_Y)
    private val midPoints = FloatArray(DOTS * X_AND_Y)
    private val highPoints = FloatArray(DOTS * X_AND_Y)

    override fun draw(canvas: Canvas, frame: RingFrame, paint: Paint) {
        val alpha = paint.alpha
        paint.strokeWidth = SIZE_DP * density
        paint.strokeCap = Paint.Cap.ROUND
        for (dot in 0 until DOTS) move(dot, frame)

        var usedBass = 0
        var usedMid = 0
        var usedHigh = 0
        for (dot in 0 until DOTS) {
            val fade = (1f - way[dot]) * bright[dot]
            if (fade <= MIN_FADE) continue
            val away = frame.from + frame.room * way[dot]
            val band = Spokes.band(spokes[dot])
            when {
                band < BASS_END -> {
                    bassPoints.point(usedBass, frame, spokes[dot], away)
                    usedBass += X_AND_Y
                }
                band < MID_END -> {
                    midPoints.point(usedMid, frame, spokes[dot], away)
                    usedMid += X_AND_Y
                }
                else -> {
                    highPoints.point(usedHigh, frame, spokes[dot], away)
                    usedHigh += X_AND_Y
                }
            }
        }

        paint.color = frame.primaryColour
        paint.alpha = alpha
        if (usedBass > 0) canvas.drawPoints(bassPoints, 0, usedBass, paint)

        paint.color = frame.secondaryColour
        paint.alpha = (alpha * 0.92f).toInt()
        if (usedMid > 0) canvas.drawPoints(midPoints, 0, usedMid, paint)

        paint.color = frame.highlightColour
        paint.alpha = (alpha * (0.85f + 0.15f * frame.beat)).toInt().coerceAtMost(255)
        if (usedHigh > 0) canvas.drawPoints(highPoints, 0, usedHigh, paint)

        paint.color = frame.primaryColour
        paint.alpha = alpha
    }

    private fun move(dot: Int, frame: RingFrame) {
        val level = frame.levels[Spokes.band(spokes[dot])]
        val boost = level * 1.1f + frame.beat * 0.7f
        way[dot] += frame.passed / LIFE_MS * (SLOWEST + boost)
        if (way[dot] < 1f) return
        way[dot] = 0f
        spokes[dot] = random.nextInt(Spokes.COUNT)
        val loud = frame.levels[Spokes.band(spokes[dot])]
        bright[dot] = (DIMMEST + loud + frame.beat * 0.25f).coerceAtMost(1f)
    }

    private companion object {
        const val DOTS = 96
        const val BASS_END = 8
        const val MID_END = 20
        const val SIZE_DP = 3.5f
        const val LIFE_MS = 820f
        const val SLOWEST = 0.28f
        const val DIMMEST = 0.55f
        const val MIN_FADE = 0.08f
    }
}

/**
 * Concentric broken-arc orbital grooves rotating at alternating speeds with album-art
 * colour harmony, bass/beat-reactive thickness, soft glow, and leading orbital nodes.
 */
private class RingOrbit(private val density: Float) : RingArt {
    private val oval = RectF()
    private var phaseDeg = 0f

    override fun draw(canvas: Canvas, frame: RingFrame, paint: Paint) {
        val alpha = paint.alpha
        val previousStyle = paint.style
        val energy = ((frame.bass + frame.mid + frame.treble) / ZONE_COUNT).coerceIn(0f, 1f)
        val speed = BASE_SPEED_DEG_MS + energy * ENERGY_SPEED_DEG_MS + frame.beat * BEAT_SPEED_DEG_MS
        phaseDeg = (phaseDeg + frame.passed * speed) % FULL_CIRCLE_DEG

        val mixedColour = ColorUtils.blendARGB(
            frame.primaryColour,
            frame.highlightColour,
            HARMONY_BLEND
        )
        val strokeScale = density
        val baseWidth = (BASE_WIDTH_DP + frame.bass * BASS_WIDTH_DP + frame.beat * BEAT_WIDTH_DP) *
            strokeScale
        val arcSpan = (MIN_ARC_FRACTION + frame.mid * MID_ARC_FRACTION) * QUARTER_CIRCLE_DEG
        val arcWidth = (ARC_WIDTH_DP + frame.treble * TREBLE_WIDTH_DP + frame.beat * BEAT_WIDTH_DP) *
            strokeScale
        val dotRadius = (DOT_RADIUS_DP + frame.treble * DOT_TREBLE_DP + frame.beat * DOT_BEAT_DP) *
            strokeScale

        paint.strokeCap = Paint.Cap.ROUND

        for (i in 0 until RINGS) {
            val t = (i + HALF_RING) / RINGS
            val baseR = frame.from + frame.room * t
            val zone = when (i % ZONE_COUNT) {
                0 -> frame.bass
                1 -> frame.mid
                else -> frame.treble
            }
            val pulse = (zone * PULSE_DP + frame.beat * BEAT_PULSE_DP) * density * frame.strength
            val radius = baseR + pulse
            if (radius <= 0f) continue

            val colour = when (i % PALETTE_COUNT) {
                0 -> frame.primaryColour
                1 -> frame.secondaryColour
                2 -> frame.highlightColour
                else -> mixedColour
            }

            // Subtle full groove track
            paint.style = Paint.Style.STROKE
            paint.color = colour
            paint.alpha = (
                alpha * (BASE_ALPHA_MIN + (1f - t) * BASE_ALPHA_INNER + energy * BASE_ALPHA_ENERGY)
                ).toInt().coerceIn(0, MAX_ALPHA)
            paint.strokeWidth = baseWidth
            canvas.drawCircle(frame.x, frame.y, radius, paint)

            // Rotating broken-arc segment + opposing secondary arc
            val dir = if (i % 2 == 0) EVEN_SPEED else ODD_SPEED
            val startDeg = phaseDeg * dir + i * RING_PHASE_STEP_DEG
            val arcAlpha = (
                alpha * (ARC_ALPHA_BASE + frame.treble * ARC_ALPHA_TREBLE + frame.beat * ARC_ALPHA_BEAT)
                ).toInt().coerceIn(0, MAX_ALPHA)
            oval.set(frame.x - radius, frame.y - radius, frame.x + radius, frame.y + radius)

            // Soft outer glow pass
            paint.alpha = (arcAlpha * GLOW_ALPHA_FACTOR).toInt()
            paint.strokeWidth = arcWidth * GLOW_WIDTH_FACTOR
            canvas.drawArc(oval, startDeg, arcSpan, false, paint)
            canvas.drawArc(oval, startDeg + FULL_CIRCLE_DEG * HALF_RING_OFFSET, arcSpan * SECOND_ARC_SCALE, false, paint)

            // Crisp core arc pass
            paint.alpha = arcAlpha
            paint.strokeWidth = arcWidth
            canvas.drawArc(oval, startDeg, arcSpan, false, paint)
            canvas.drawArc(oval, startDeg + FULL_CIRCLE_DEG * HALF_RING_OFFSET, arcSpan * SECOND_ARC_SCALE, false, paint)

            // Leading orbital node on alternating rings
            if (i % NODE_STEP == 0) {
                val tipRad = Math.toRadians((startDeg + arcSpan).toDouble())
                val mx = frame.x + cos(tipRad).toFloat() * radius
                val my = frame.y + sin(tipRad).toFloat() * radius
                paint.style = Paint.Style.FILL
                paint.alpha = (
                    alpha * (DOT_ALPHA_BASE + frame.treble * DOT_ALPHA_TREBLE)
                    ).toInt().coerceIn(0, MAX_ALPHA)
                canvas.drawCircle(mx, my, dotRadius, paint)
            }
        }

        paint.style = previousStyle
        paint.color = frame.primaryColour
        paint.alpha = alpha
    }

    private companion object {
        const val RINGS = 7
        const val ZONE_COUNT = 3
        const val PALETTE_COUNT = 4
        const val NODE_STEP = 2
        const val HALF_RING = 0.5f
        const val HALF_RING_OFFSET = 0.5f
        const val FULL_CIRCLE_DEG = 360f
        const val QUARTER_CIRCLE_DEG = 90f
        const val RING_PHASE_STEP_DEG = 48.7f
        const val BASE_SPEED_DEG_MS = 0.045f
        const val ENERGY_SPEED_DEG_MS = 0.065f
        const val BEAT_SPEED_DEG_MS = 0.035f
        const val EVEN_SPEED = 0.85f
        const val ODD_SPEED = -0.60f
        const val HARMONY_BLEND = 0.5f
        const val PULSE_DP = 2.6f
        const val BEAT_PULSE_DP = 1.8f
        const val BASE_WIDTH_DP = 0.9f
        const val BASS_WIDTH_DP = 1.4f
        const val BEAT_WIDTH_DP = 0.6f
        const val ARC_WIDTH_DP = 1.7f
        const val TREBLE_WIDTH_DP = 1.8f
        const val GLOW_WIDTH_FACTOR = 2.4f
        const val GLOW_ALPHA_FACTOR = 0.30f
        const val MIN_ARC_FRACTION = 0.35f
        const val MID_ARC_FRACTION = 1.4f
        const val SECOND_ARC_SCALE = 0.55f
        const val BASE_ALPHA_MIN = 0.14f
        const val BASE_ALPHA_INNER = 0.18f
        const val BASE_ALPHA_ENERGY = 0.18f
        const val ARC_ALPHA_BASE = 0.42f
        const val ARC_ALPHA_TREBLE = 0.38f
        const val ARC_ALPHA_BEAT = 0.15f
        const val DOT_RADIUS_DP = 1.8f
        const val DOT_TREBLE_DP = 1.5f
        const val DOT_BEAT_DP = 0.8f
        const val DOT_ALPHA_BASE = 0.55f
        const val DOT_ALPHA_TREBLE = 0.45f
        const val MAX_ALPHA = 255
    }
}
