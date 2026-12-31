/*
 * VisualRenderer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

@file:Suppress("MagicNumber") // texture units and the drawing's own numbers

package org.moire.ultrasonic.visual

import android.content.res.Resources
import android.graphics.Bitmap
import android.opengl.GLES30
import android.opengl.GLSurfaceView
import android.opengl.GLUtils
import java.nio.ByteBuffer
import java.nio.ByteOrder
import javax.microedition.khronos.egl.EGLConfig
import javax.microedition.khronos.opengles.GL10
import kotlin.math.PI
import kotlin.random.Random
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.SoundLevels
import org.moire.ultrasonic.view.RingStyle
import timber.log.Timber

/**
 * The visualizer's styles, in the order every Discus offers them. [key] is what is saved. On the
 * player those with a [ring] move around the record and the others behind the whole page; in full
 * screen all of them fill it.
 */
enum class Visual(val key: String, val title: Int, val shader: Int, val ring: RingStyle? = null) {
    GROOVES("grooves", R.string.settings_visualizer_grooves, R.raw.visual_grooves),
    ORBIT("orbit", R.string.settings_visualizer_orbit, R.raw.visual_orbit, RingStyle.ORBIT),
    LANDSCAPE("landscape", R.string.settings_visualizer_landscape, R.raw.visual_landscape),
    INK("ink", R.string.settings_visualizer_ink, R.raw.visual_ink),
    AURORA("aurora", R.string.settings_visualizer_aurora, R.raw.visual_aurora),
    RIPPLES("ripples", R.string.settings_visualizer_ripples, R.raw.visual_ripples),
    PIXELS("pixels", R.string.settings_visualizer_pixels, R.raw.visual_pixels, RingStyle.PIXELS),
    PARTICLES(
        "particles",
        R.string.settings_visualizer_particles,
        R.raw.visual_particles,
        RingStyle.PARTICLES
    ),
    BARS("bars", R.string.settings_visualizer_bars, R.raw.visual_bars, RingStyle.BARS);

    fun step(by: Int) = entries[(ordinal + by).mod(entries.size)]

    companion object {
        /** "waves" was a ring of its own before the list became the same everywhere. */
        fun parse(key: String?) = when (key) {
            "waves" -> RIPPLES
            else -> entries.firstOrNull { it.key == key } ?: GROOVES
        }
    }
}

/** How strongly the visualizer answers the music. */
enum class Reactivity(val key: String, val gain: Float) {
    CALM("calm", 0.65f),
    BALANCED("balanced", 1f),
    VIVID("vivid", 1.35f);

    companion object {
        fun parse(key: String?) = entries.firstOrNull { it.key == key } ?: BALANCED
    }
}

/** A song's picture and colours, ready for the graphics chip. */
class SongLook(val cover: Bitmap?, val wide: Bitmap?, val colours: IntArray)

/**
 * Draws one visual. The fields are set from the screen's thread; drawing and the sound are
 * worked out on the graphics thread.
 */
class VisualRenderer(private val resources: Resources) : GLSurfaceView.Renderer {
    @Volatile
    var wanted = Visual.GROOVES

    @Volatile
    var playing = false

    @Volatile
    var calm = false

    @Volatile
    var reactivity = 1.0f

    @Volatile
    var songSeconds = 0.0

    @Volatile
    var look: SongLook? = null

    /** Paused, and the last sound has left the picture: nothing more to draw. */
    @Volatile
    var drained = false
        private set

    /** How much of the screen's width and height the picture is drawn at, before steps. */
    @Volatile
    var scale = 0.75f

    /** Told, on the drawing thread, when the sound can no longer be read, and when it can. */
    var onDeaf: (Boolean) -> Unit = {}

    private val spectrum = VisualSpectrum()
    private val history = VisualHistory()
    private val motion = VisualMotion()
    private val steppers = Visual.entries.map { VisualStepper(STEPS) }
    private val programs = HashMap<Visual, Int>()
    private val textures = IntArray(4)
    private val buffer = IntArray(1)
    private val drawing = IntArray(1)
    private var drawnWidth = 0
    private var drawnHeight = 0
    private val levels = direct(history.pixels.size)
    private val colours = FloatArray(12)
    private var shownLook: SongLook? = null
    private var shown = Visual.GROOVES
    private var fade = 0f
    private var width = 1
    private var height = 1
    private var last = 0L
    private var seconds = 0.0
    private var still = 0.0
    private var deaf = 0.0

    override fun onSurfaceCreated(gl: GL10?, config: EGLConfig?) {
        programs.clear()
        shownLook = null
        drawnWidth = 0
        GLES30.glGenRenderbuffers(1, drawing, 0)
        GLES30.glGenFramebuffers(1, buffer, 0)
        GLES30.glGenTextures(textures.size, textures, 0)
        for (unit in textures.indices) {
            GLES30.glActiveTexture(GLES30.GL_TEXTURE0 + unit)
            GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, textures[unit])
            val filter = if (unit == NOISE) GLES30.GL_NEAREST else GLES30.GL_LINEAR
            param(GLES30.GL_TEXTURE_MIN_FILTER, filter)
            param(GLES30.GL_TEXTURE_MAG_FILTER, filter)
            param(GLES30.GL_TEXTURE_WRAP_S, GLES30.GL_CLAMP_TO_EDGE)
            param(GLES30.GL_TEXTURE_WRAP_T, GLES30.GL_CLAMP_TO_EDGE)
        }
        upload(LEVELS, VISUAL_BANDS, VISUAL_ROWS, levels)
        upload(NOISE, TABLE, TABLE, noise())
    }

    private fun param(name: Int, value: Int) =
        GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, name, value)

    private fun upload(unit: Int, wide: Int, high: Int, pixels: ByteBuffer) {
        GLES30.glActiveTexture(GLES30.GL_TEXTURE0 + unit)
        GLES30.glTexImage2D(
            GLES30.GL_TEXTURE_2D,
            0,
            GLES30.GL_RGBA,
            wide,
            high,
            0,
            GLES30.GL_RGBA,
            GLES30.GL_UNSIGNED_BYTE,
            pixels
        )
    }

    /** Random values from a table: reckoned on the chip they would show as cuts. */
    private fun noise(): ByteBuffer {
        val values = Random(7).nextBytes(PERIOD * PERIOD)
        val pixels = direct(TABLE * TABLE * 4)
        for (y in 0 until TABLE) {
            for (x in 0 until TABLE) {
                val row = y % PERIOD * PERIOD
                pixels.put(values[row + x % PERIOD]).put(values[row + (x + 1) % PERIOD])
                pixels.put(0).put(-1)
            }
        }
        pixels.position(0)
        return pixels
    }

    private fun direct(size: Int) = ByteBuffer.allocateDirect(size).order(ByteOrder.nativeOrder())

    override fun onSurfaceChanged(gl: GL10?, wide: Int, high: Int) {
        width = wide
        height = high
    }

    /**
     * The picture is drawn smaller than the screen and stretched over it. The surface itself
     * keeps its size: changing that shows a cut off picture for a moment.
     */
    private fun target(wide: Int, high: Int) {
        GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, buffer[0])
        if (wide != drawnWidth || high != drawnHeight) {
            drawnWidth = wide
            drawnHeight = high
            GLES30.glBindRenderbuffer(GLES30.GL_RENDERBUFFER, drawing[0])
            GLES30.glRenderbufferStorage(GLES30.GL_RENDERBUFFER, GLES30.GL_RGBA8, wide, high)
            GLES30.glFramebufferRenderbuffer(
                GLES30.GL_FRAMEBUFFER,
                GLES30.GL_COLOR_ATTACHMENT0,
                GLES30.GL_RENDERBUFFER,
                drawing[0]
            )
        }
        GLES30.glViewport(0, 0, wide, high)
    }

    private fun stretch() {
        GLES30.glBindFramebuffer(GLES30.GL_READ_FRAMEBUFFER, buffer[0])
        GLES30.glBindFramebuffer(GLES30.GL_DRAW_FRAMEBUFFER, 0)
        GLES30.glBlitFramebuffer(
            0,
            0,
            drawnWidth,
            drawnHeight,
            0,
            0,
            width,
            height,
            GLES30.GL_COLOR_BUFFER_BIT,
            GLES30.GL_LINEAR
        )
    }

    /** Starts counting again after a stop, so the first frame is not one long step. */
    fun wake() {
        last = 0L
        still = 0.0
        drained = false
    }

    override fun onDrawFrame(gl: GL10?) {
        val started = System.nanoTime()
        val gap = if (last == 0L) 1.0 / 60 else (started - last) / NANOS
        val dt = gap.coerceIn(0.001, 0.1)
        last = started
        val playing = playing
        hear(dt, playing)
        swap(dt)
        val part = scale * when (steppers[shown.ordinal].level) {
            0 -> 1f
            1 -> 0.75f
            else -> 0.5f
        } * if (calm) 0.66f else 1f
        target((width * part).toInt().coerceAtLeast(1), (height * part).toInt().coerceAtLeast(1))
        draw(dt)
        stretch()
        still = if (playing || !motion.still) 0.0 else still + dt
        drained = still > VISUAL_ROWS / ROWS_PER_SECOND + 1
        GLES30.glFinish()
        val stepper = steppers[shown.ordinal]
        if (playing) stepper.add((System.nanoTime() - started) / NANOS, gap)
    }

    /** Drawn at half the pictures a second. */
    val halfRate get() = steppers[wanted.ordinal].level >= STEPS

    private fun hear(dt: Double, playing: Boolean) {
        val rate = SoundLevels.heard(spectrum.window)
        // Sound that cannot be read gets no made up movement: only the calm ink.
        val before = deaf > DEAF_AFTER
        deaf = if (playing && !SoundLevels.readable) deaf + dt else 0.0
        if (before != deaf > DEAF_AFTER) {
            Timber.i("Sound readable for the visuals: %s", before)
            onDeaf(!before)
        }
        spectrum.update(dt, playing, rate)
        motion.step(dt, spectrum, playing, calm || deaf > DEAF_AFTER)
        if (history.advance(dt, spectrum.levels)) {
            levels.position(0)
            levels.put(history.pixels).position(0)
            upload(LEVELS, VISUAL_BANDS, VISUAL_ROWS, levels)
        }
    }

    /** A dip into black between two visuals, and the way in. */
    private fun swap(dt: Double) {
        val goal = if (deaf > DEAF_AFTER) Visual.INK else wanted
        if (goal != shown && fade > 0f) {
            fade = (fade - (dt / FADE_OUT).toFloat()).coerceAtLeast(0f)
        } else {
            if (goal != shown) {
                shown = goal
            }
            fade = (fade + (dt / FADE_IN).toFloat()).coerceAtMost(1f)
        }
        val next = look
        if (next !== shownLook) {
            shownLook = next
            next?.cover?.let { texture(COVER, it) }
            next?.wide?.let { texture(WIDE, it) }
        }
    }

    private fun texture(unit: Int, picture: Bitmap) {
        GLES30.glActiveTexture(GLES30.GL_TEXTURE0 + unit)
        GLUtils.texImage2D(GLES30.GL_TEXTURE_2D, 0, picture, 0)
    }

    private fun draw(dt: Double) {
        val program = programs.getOrPut(shown) { build(shown) }
        GLES30.glClearColor(0f, 0f, 0f, 1f)
        GLES30.glClear(GLES30.GL_COLOR_BUFFER_BIT)
        if (program == 0) return
        GLES30.glUseProgram(program)
        fun at(name: String) = GLES30.glGetUniformLocation(program, name)
        SAMPLERS.forEachIndexed { unit, name -> GLES30.glUniform1i(at(name), unit) }
        glide(dt)
        seconds += dt
        val still = calm || deaf > DEAF_AFTER
        val count = history.count
        val gain = reactivity.coerceIn(0.4f, 1.6f)
        GLES30.glUniform4f(
            at("Clock"),
            (seconds % ROUND).toFloat(),
            (motion.flow % ROUND).toFloat(),
            (motion.pulse * gain).coerceIn(0.0, 1.6).toFloat(),
            motion.light.toFloat()
        )
        GLES30.glUniform4f(
            at("Sound"),
            if (still) 0.4f else (spectrum.bass * gain).coerceIn(0f, 1.6f),
            if (still) 0.3f else (spectrum.mid * gain).coerceIn(0f, 1.6f),
            if (still) 0.15f else (spectrum.high * gain).coerceIn(0f, 1.6f),
            (count % 1).toFloat()
        )
        val turn = if (still) 0.0 else songSeconds * DEGREES_PER_SECOND % 360 * PI / 180
        val cover = if (shownLook?.cover == null) 0f else 1f
        GLES30.glUniform4f(
            at("Frame"),
            width.toFloat() / height,
            drawnHeight.toFloat(),
            turn.toFloat(),
            cover
        )
        COLOURS.forEachIndexed { i, name ->
            GLES30.glUniform3f(at(name), colours[i * 3], colours[i * 3 + 1], colours[i * 3 + 2])
        }
        GLES30.glUniform1f(at("Rows"), (count % 4000).toFloat())
        GLES30.glUniform1f(at("Fade"), fade)
        GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, 3)
    }

    /** A new song's colours wash in smoothly over about a second, preserving vibrancy. */
    private fun glide(dt: Double) {
        val goals = shownLook?.colours ?: return
        val step = (1.0 - kotlin.math.exp(-dt * 2.4)).toFloat().coerceIn(0f, 1f)
        for (i in 0 until 4) {
            val colour = goals[i % goals.size]
            val rGoal = (colour shr 16 and 0xFF) / 255f
            val gGoal = (colour shr 8 and 0xFF) / 255f
            val bGoal = (colour and 0xFF) / 255f
            val idx = i * 3
            var r = colours[idx] + (rGoal - colours[idx]) * step
            var g = colours[idx + 1] + (gGoal - colours[idx + 1]) * step
            var b = colours[idx + 2] + (bGoal - colours[idx + 2]) * step
            // Subtle saturation boost so cross-hue transitions stay vivid instead of graying out.
            val luma = 0.299f * r + 0.587f * g + 0.114f * b
            val sat = 1.12f
            r = (luma + (r - luma) * sat).coerceIn(0f, 1f)
            g = (luma + (g - luma) * sat).coerceIn(0f, 1f)
            b = (luma + (b - luma) * sat).coerceIn(0f, 1f)
            colours[idx] = r
            colours[idx + 1] = g
            colours[idx + 2] = b
        }
    }

    private fun build(visual: Visual): Int {
        fun read(id: Int) = resources.openRawResource(id).bufferedReader().use { it.readText() }
        val fragment = read(R.raw.visual_common) + "\n" + read(visual.shader) +
            "\nvoid main() { fragment = vec4(picture(uv0) * Fade, 1.0); }\n"
        val program = GLES30.glCreateProgram()
        val shaders = mutableListOf<Int>()
        for ((kind, source) in listOf(
            GLES30.GL_VERTEX_SHADER to VERTEX,
            GLES30.GL_FRAGMENT_SHADER to fragment
        )) {
            val shader = GLES30.glCreateShader(kind)
            GLES30.glShaderSource(shader, source)
            GLES30.glCompileShader(shader)
            val log = GLES30.glGetShaderInfoLog(shader)
            if (log.isNotBlank()) Timber.w("The visual %s: %s", visual, log)
            GLES30.glAttachShader(program, shader)
            shaders.add(shader)
        }
        GLES30.glLinkProgram(program)
        shaders.forEach { shader ->
            GLES30.glDetachShader(program, shader)
            GLES30.glDeleteShader(shader)
        }
        val linked = IntArray(1)
        GLES30.glGetProgramiv(program, GLES30.GL_LINK_STATUS, linked, 0)
        if (linked[0] == 0) {
            Timber.w("The visual %s does not build here", visual)
            GLES30.glDeleteProgram(program)
            return 0
        }
        return program
    }

    companion object {
        /** Full, three quarters, half, and half at 30 pictures a second. */
        const val STEPS = 3
        private const val LEVELS = 0
        private const val COVER = 1
        private const val NOISE = 2
        private const val WIDE = 3
        private const val TABLE = 128
        private const val PERIOD = 127
        private const val NANOS = 1e9
        private const val FADE_OUT = 0.16
        private const val FADE_IN = 0.38
        private const val DEAF_AFTER = 3.0
        private const val ROUND = 3600.0
        private const val DEGREES_PER_SECOND = 20.0
        private val SAMPLERS = listOf("Levels", "Cover", "Noise", "Wide")
        private val COLOURS = listOf("ColourA", "ColourB", "ColourC", "ColourD")

        // One triangle over everything; uv counts downwards, as on the PC.
        private const val VERTEX = """#version 300 es
            out vec2 uv0;
            void main() {
                vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
                uv0 = vec2(p.x, 1.0 - p.y);
                gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
            }"""
    }
}
