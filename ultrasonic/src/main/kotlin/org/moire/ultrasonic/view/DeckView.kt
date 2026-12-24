/*
 * DeckView.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.PointF
import android.graphics.RectF
import android.graphics.Shader
import android.view.View
import android.view.ViewGroup
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/** What car mode shows while nobody touches it. */
enum class StandbyLook(val key: String, val create: (Context) -> DeckView) {
    VINYL("vinyl", ::VinylDeck),
    CD("cd", ::CdDeck),
    CASSETTE("cassette", ::CassetteDeck);

    companion object {
        fun parse(key: String?): StandbyLook = entries.firstOrNull { it.key == key } ?: VINYL
    }
}

/** A piece of a deck. It draws in the deck's own measures, whatever the size of the screen. */
@SuppressLint("ViewConstructor") // only made in code
class DeckPart(
    context: Context,
    val place: RectF,
    val pivot: PointF = PointF(place.centerX(), place.centerY()),
    private val picture: Canvas.() -> Unit
) : View(context) {
    override fun onDraw(canvas: Canvas) {
        val scale = width / place.width()
        canvas.scale(scale, scale)
        canvas.translate(-place.left, -place.top)
        canvas.picture()
    }
}

/**
 * A machine that plays the song: [wide] by [tall] in measures of its own. Only the parts that
 * move are drawn again, and those that turn are kept as pictures: a small phone can do that.
 */
abstract class DeckView(context: Context, private val wide: Float, private val tall: Float) :
    ViewGroup(context) {
    private val spins = mutableListOf<DiscSpin>()

    /** Where the cover goes. */
    protected abstract val coverPlace: RectF

    /** Paints the cover, or a plain colour without one. */
    protected val coverPaint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG).apply {
        color = LABEL
    }

    var title: String = ""
        set(value) {
            if (field == value) return
            field = value
            redraw()
        }

    fun setCover(bitmap: Bitmap?) {
        coverPaint.shader = bitmap?.let(::shaderOf)
        redraw()
    }

    /** The middle of the cover fills its place. */
    private fun shaderOf(bitmap: Bitmap) =
        BitmapShader(bitmap, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP).apply {
            val place = coverPlace
            val scale = max(place.width() / bitmap.width, place.height() / bitmap.height)
            setLocalMatrix(
                Matrix().apply {
                    setScale(scale, scale)
                    postTranslate(
                        place.centerX() - bitmap.width * scale / 2,
                        place.centerY() - bitmap.height * scale / 2
                    )
                }
            )
        }

    private fun redraw() {
        for (i in 0 until childCount) getChildAt(i).invalidate()
    }

    protected fun part(
        place: RectF,
        pivot: PointF = PointF(place.centerX(), place.centerY()),
        picture: Canvas.() -> Unit
    ) = DeckPart(context, place, pivot, picture).also(::addView)

    protected fun wholePart(picture: Canvas.() -> Unit) = part(RectF(0f, 0f, wide, tall)) {
        picture()
    }

    /** A round part that turns once in [turnMs] of the song; below zero, the other way. */
    protected fun turningPart(
        x: Float,
        y: Float,
        radius: Float,
        turnMs: Long,
        picture: Canvas.() -> Unit
    ) = part(RectF(x - radius, y - radius, x + radius, y + radius)) { picture() }.also { disc ->
        disc.setLayerType(LAYER_TYPE_HARDWARE, null)
        spins += DiscSpin(turnMs) { disc }
    }

    /** Whether the parts turn while the song plays; without it they stand still. */
    fun setMoving(on: Boolean) = spins.forEach {
        it.allowed = on
        it.visible = on
    }

    fun setPlaying(on: Boolean) = spins.forEach { it.playing = on }

    /** The song is [positionMs] in, or there is none if [durationMs] is unknown. */
    fun at(positionMs: Long, durationMs: Long, speed: Float) {
        spins.forEach { it.at(positionMs, speed) }
        val known = durationMs > 0
        onProgress(if (known) (positionMs.toFloat() / durationMs).coerceIn(0f, 1f) else null)
    }

    /** How much of the song is over; null without a song. */
    protected open fun onProgress(part: Float?) = Unit

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        val scale = min(width / wide, height / tall)
        val left = (width - wide * scale) / 2
        val top = (height - tall * scale) / 2
        for (i in 0 until childCount) {
            val part = getChildAt(i) as DeckPart
            part.layout(
                (left + part.place.left * scale).roundToInt(),
                (top + part.place.top * scale).roundToInt(),
                (left + part.place.right * scale).roundToInt(),
                (top + part.place.bottom * scale).roundToInt()
            )
            part.pivotX = (part.pivot.x - part.place.left) * scale
            part.pivotY = (part.pivot.y - part.place.top) * scale
        }
    }

    override fun onDetachedFromWindow() {
        spins.forEach(DiscSpin::stop)
        super.onDetachedFromWindow()
    }

    protected companion object {
        val LABEL = Color.rgb(0xB5, 0x62, 0x3A)

        fun fill(colour: Int) = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = colour }

        fun line(colour: Int, wide: Float) = fill(colour).apply {
            style = Paint.Style.STROKE
            strokeWidth = wide
            strokeCap = Paint.Cap.ROUND
        }
    }
}
