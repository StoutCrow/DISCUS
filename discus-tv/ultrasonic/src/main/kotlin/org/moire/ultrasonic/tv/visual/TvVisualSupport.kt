/*
 * TvVisualSupport.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

@file:Suppress("MagicNumber") // shader palette brightness and frame timings

package org.moire.ultrasonic.tv.visual

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Color
import android.opengl.GLSurfaceView
import android.view.ContextThemeWrapper
import android.view.ViewGroup
import android.widget.FrameLayout
import androidx.core.graphics.ColorUtils
import com.google.android.material.color.MaterialColors
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.SoundLevels
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.tv.TvAccentTheme
import org.moire.ultrasonic.tv.TvStyleSettings
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.ThemeSettings
import timber.log.Timber

private const val COPPER = 0xFFE3A06B.toInt()
private const val LEAST_BRIGHT = 170

/** Shared cover-palette and [SongLook] builder for TV visualizers and Complex mode. */
object TvVisualPalette {
    /** A colour too dark to be seen on black is made lighter; its hue stays. */
    fun lifted(colour: Int): Int {
        val top = maxOf(Color.red(colour), Color.green(colour), Color.blue(colour))
        return when {
            top >= LEAST_BRIGHT -> colour

            top < 8 -> Color.rgb(LEAST_BRIGHT, LEAST_BRIGHT, LEAST_BRIGHT)

            else -> Color.rgb(
                Color.red(colour) * LEAST_BRIGHT / top,
                Color.green(colour) * LEAST_BRIGHT / top,
                Color.blue(colour) * LEAST_BRIGHT / top
            )
        }
    }

    fun shades(colour: Int): IntArray {
        fun mix(to: Int, part: Float) = ColorUtils.blendARGB(colour, to, part)
        return intArrayOf(
            colour,
            mix(Color.WHITE, 0.35f),
            mix(Color.BLACK, 0.3f),
            mix(Color.WHITE, 0.6f)
        )
    }

    private fun fallbackAccent(): Int = TvStyleSettings.accentTheme.color ?: COPPER

    /** The chosen accent in four shades, else the cover's colours, else copper. */
    fun colours(context: Context, cover: Bitmap?, useAlbumAccent: Boolean = true): IntArray {
        val themeColor = TvStyleSettings.accentTheme.color
        val overlay = ThemeSettings.accentOverlay(ThemeSettings.accent)
        if (!useAlbumAccent || overlay != null || themeColor != null && TvStyleSettings.accentTheme == TvAccentTheme.ULTRASONIC_2009 && !useAlbumAccent) {
            val accent = when {
                themeColor != null && !useAlbumAccent -> themeColor
                overlay != null -> {
                    val themed = ContextThemeWrapper(ContextThemeWrapper(context, context.theme), overlay)
                    MaterialColors.getColor(
                        themed,
                        androidx.appcompat.R.attr.colorPrimary,
                        fallbackAccent()
                    )
                }
                else -> fallbackAccent()
            }
            return shades(lifted(accent))
        }
        if (cover == null) return shades(lifted(fallbackAccent()))
        val (main, top, bottom) = CoverColor.palette(cover)
        return intArrayOf(main, bottom, top, shades(lifted(main))[1]).map(::lifted).toIntArray()
    }

    /** Static theme accent (#e3a06b dark / #8a4a1f light) or selected TV accent preset. */
    fun staticAccent(context: Context): Int =
        TvStyleSettings.accentTheme.color
            ?: MaterialColors.getColor(context, R.attr.accentFallbackColor, COPPER)

    /** Readable high-contrast accent for text, progress bars, and lyric sweep on dark TV UI. */
    fun uiAccent(context: Context, cover: Bitmap?, useAlbumAccent: Boolean): Int {
        val base = if (useAlbumAccent && cover != null) {
            CoverColor.dominant(cover)
        } else {
            val themeColor = TvStyleSettings.accentTheme.color
            val overlay = ThemeSettings.accentOverlay(ThemeSettings.accent)
            when {
                themeColor != null -> themeColor
                overlay != null -> {
                    val themed = ContextThemeWrapper(ContextThemeWrapper(context, context.theme), overlay)
                    MaterialColors.getColor(themed, androidx.appcompat.R.attr.colorPrimary, fallbackAccent())
                }
                else -> fallbackAccent()
            }
        }
        return CoverColor.accent(0xFF121214.toInt(), Color.WHITE, lifted(base), contrast = 4.5)
    }

    suspend fun loadLook(
        context: Context,
        images: ImageLoaderProvider,
        track: Track,
        useAlbumAccent: Boolean = true
    ): SongLook = withContext(Dispatchers.Default) {
        val cover = runCatching {
            val found = images.getImageLoader().getImage(track, large = true, 720).await()
            val soft = if (found.config == Bitmap.Config.HARDWARE) {
                found.copy(Bitmap.Config.ARGB_8888, false)
            } else {
                found
            }
            Bitmap.createScaledBitmap(soft, 512, 512, true)
        }.onFailure {
            if (it is CancellationException) throw it
            Timber.i(it, "No cover for the visual")
        }.getOrNull()
        val wide = cover?.let {
            val middle = Bitmap.createScaledBitmap(it, 128, 128, true)
            Bitmap.createScaledBitmap(middle, 32, 32, true)
        }
        SongLook(cover, wide, colours(context, cover, useAlbumAccent))
    }

    fun fromCover(context: Context, cover: Bitmap?, useAlbumAccent: Boolean): SongLook {
        val soft = cover?.let {
            val copy = if (it.config == Bitmap.Config.HARDWARE) {
                it.copy(Bitmap.Config.ARGB_8888, false)
            } else {
                it
            }
            Bitmap.createScaledBitmap(copy, 512, 512, true)
        }
        val wide = soft?.let {
            val middle = Bitmap.createScaledBitmap(it, 128, 128, true)
            Bitmap.createScaledBitmap(middle, 32, 32, true)
        }
        return SongLook(soft, wide, colours(context, soft, useAlbumAccent))
    }
}

/**
 * Lightweight GLSL visualizer backdrop for Complex mode on [TvPlayer] and [TvStage].
 * Renders at reduced internal resolution and pauses cleanly when hidden.
 */
class TvVisualBackdrop(private val context: Context) {
    val renderer = VisualRenderer(context.resources)
    private var glView: GLSurfaceView? = null
    private var runJob: Job? = null

    fun attach(container: FrameLayout) {
        if (glView != null) return
        val view = GLSurfaceView(context).apply {
            setEGLContextClientVersion(3)
            setRenderer(renderer)
            renderMode = GLSurfaceView.RENDERMODE_WHEN_DIRTY
            addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ ->
                renderer.scale = if (height > 1080) 0.45f else 0.65f
            }
        }
        renderer.calm = !ValueAnimator.areAnimatorsEnabled()
        syncSettings()
        container.addView(
            view,
            0,
            FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.MATCH_PARENT
            )
        )
        glView = view
    }

    fun detach(container: FrameLayout) {
        stop()
        glView?.let { container.removeView(it) }
        glView = null
    }

    fun syncSettings() {
        renderer.wanted = TvStyleSettings.visual
        renderer.reactivity = TvStyleSettings.reactivity.gain
        renderer.wake()
    }

    fun setLook(look: SongLook?) {
        renderer.look = look
        renderer.wake()
    }

    fun start(scope: CoroutineScope, playback: PlaybackRepository) {
        val view = glView ?: return
        if (runJob?.isActive == true) return
        syncSettings()
        runJob = scope.launch {
            SoundLevels.soundWanted = true
            renderer.wake()
            view.onResume()
            try {
                coroutineScope {
                    launch {
                        playback.snapshot.collect { now ->
                            renderer.playing = now.isPlaying
                        }
                    }
                    launch {
                        while (true) {
                            renderer.songSeconds =
                                playback.readProgress().currentPositionMs / 1000.0
                            delay(if (renderer.playing) HALF_MS else ASLEEP_MS)
                        }
                    }
                    launch { drive(view) }
                    awaitCancellation()
                }
            } finally {
                SoundLevels.soundWanted = false
                view.onPause()
            }
        }
    }

    fun stop() {
        runJob?.cancel()
        runJob = null
    }

    private suspend fun drive(view: GLSurfaceView) {
        var asleep = false
        while (true) {
            if (renderer.drained && !renderer.playing) {
                asleep = true
                delay(ASLEEP_MS)
                continue
            }
            if (asleep) renderer.wake()
            asleep = false
            view.requestRender()
            delay(
                when {
                    renderer.calm -> CALM_MS
                    renderer.halfRate -> HALF_MS
                    else -> FULL_MS
                }
            )
        }
    }

    private companion object {
        const val FULL_MS = 22L
        const val HALF_MS = 33L
        const val CALM_MS = 50L
        const val ASLEEP_MS = 100L
    }
}
