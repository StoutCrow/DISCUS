/*
 * WidgetDeck.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.text.TextPaint
import android.text.TextUtils
import android.util.LruCache
import org.moire.ultrasonic.view.analog.AnalogArt
import org.moire.ultrasonic.view.analog.AnalogDecks
import org.moire.ultrasonic.view.analog.AnalogLook
import org.moire.ultrasonic.view.analog.ArtPicture
import org.moire.ultrasonic.view.analog.Place
import org.moire.ultrasonic.view.analog.StagePictures

/** One picture of a deck of Analog mode as it stands at a moment of the song. */
@Suppress("MagicNumber") // a drawing
object WidgetDeck {
    data class Wish(val look: AnalogLook, val side: Int, val title: String)

    private class Part(val place: Place, val bitmap: Bitmap)

    private class Parts(val scale: Double, val frame: Place, val all: List<Part>)

    private const val KEPT = 2

    // Painting them takes a small phone a second or more; then they only have to be put together.
    private val kept = LruCache<Pair<AnalogLook, Int>, Parts>(KEPT)

    private fun frameOf(look: AnalogLook) = when (look) {
        AnalogLook.VINYL -> Place(0.0, -4.0, 284.0, 254.0)
        AnalogLook.CD -> Place(20.0, 0.0, 250.0, 250.0)
        AnalogLook.CASSETTE -> Place(0.0, 25.0, 290.0, 200.0)
    }

    private fun partsOf(look: AnalogLook, side: Int): Parts {
        kept[look to side]?.let { return it }
        val frame = frameOf(look)
        val scale = side / maxOf(frame.width, frame.height)
        val art = AnalogArt
        val pictures: List<ArtPicture> = when (look) {
            AnalogLook.VINYL -> listOf(
                art.platter(scale),
                art.recordTurning(scale),
                art.armShadow(scale),
                art.arm(scale)
            )

            AnalogLook.CD -> listOf(art.cdWell(scale), art.cdTurning(scale), art.cdHub(scale))

            AnalogLook.CASSETTE -> listOf(
                art.cassetteInside(scale),
                art.tapePack(scale),
                art.cassetteGlass(scale),
                art.cassetteShell(scale),
                art.reelHub(scale)
            )
        }
        val parts = Parts(scale, frame, pictures.map { Part(it.place, StagePictures.bitmap(it)) })
        kept.put(look to side, parts)
        return parts
    }

    /** [part]: how much of the song is over, from 0 to 1. */
    fun draw(wish: Wish, cover: Bitmap?, part: Double): Bitmap {
        val parts = partsOf(wish.look, wish.side)
        val all = Bitmap.createBitmap(
            (parts.frame.width * parts.scale).toInt().coerceAtLeast(1),
            (parts.frame.height * parts.scale).toInt().coerceAtLeast(1),
            Bitmap.Config.ARGB_8888
        )
        val canvas = Canvas(all)
        // From here on in the units of the drawing.
        canvas.scale(parts.scale.toFloat(), parts.scale.toFloat())
        canvas.translate(-parts.frame.x.toFloat(), -parts.frame.y.toFloat())
        when (wish.look) {
            AnalogLook.VINYL -> record(canvas, parts.all, cover, part)
            AnalogLook.CD -> disc(canvas, parts.all, cover)
            AnalogLook.CASSETTE -> tape(canvas, parts.all, wish.title, part)
        }
        return all
    }

    private fun record(canvas: Canvas, parts: List<Part>, cover: Bitmap?, part: Double) {
        val (platter, turning, shadow) = parts
        val arm = parts.last()
        canvas.put(platter)
        canvas.put(turning)
        val x = AnalogDecks.RECORD_X.toFloat()
        val y = AnalogDecks.RECORD_Y.toFloat()
        canvas.label(cover, x, y, 38.5f)
        canvas.drawCircle(x, y, 3f, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = SPINDLE })
        val angle = AnalogDecks.needleAngle(part).toFloat()
        val pivotX = AnalogDecks.PIVOT_X.toFloat()
        val pivotY = AnalogDecks.PIVOT_Y.toFloat()
        canvas.save()
        canvas.translate(4f, 5f)
        canvas.rotate(angle, pivotX, pivotY)
        canvas.put(shadow)
        canvas.restore()
        canvas.save()
        canvas.rotate(angle, pivotX, pivotY)
        canvas.put(arm)
        canvas.restore()
    }

    private fun disc(canvas: Canvas, parts: List<Part>, cover: Bitmap?) {
        val (well, turning, hub) = parts
        canvas.put(well)
        canvas.put(turning)
        val radius = AnalogDecks.CD_LABEL_R.toFloat()
        canvas.label(cover, AnalogDecks.CD_X.toFloat(), AnalogDecks.CD_Y.toFloat(), radius)
        canvas.put(hub)
    }

    private fun tape(canvas: Canvas, parts: List<Part>, title: String, part: Double) {
        val (inside, pack, glass) = parts
        val (shell, hub) = parts.takeLast(2)
        val reels = listOf(AnalogDecks.LEFT_X, AnalogDecks.RIGHT_X)
        canvas.put(inside)
        reels.zip(AnalogDecks.reels(part).toList()).forEach { (x, radius) ->
            canvas.at(x, (radius / AnalogDecks.FULL).toFloat()) { put(pack) }
        }
        canvas.put(glass)
        canvas.put(shell)
        reels.forEach { x -> canvas.at(x) { put(hub) } }
        val paper = AnalogArt.PAPER
        val ink = TextPaint(Paint.ANTI_ALIAS_FLAG)
        ink.color = INK
        ink.textSize = 13f
        val room = paper.width.toFloat() - 20
        val text = TextUtils.ellipsize(title, ink, room, TextUtils.TruncateAt.END).toString()
        canvas.drawText(text, paper.x.toFloat() + 10, paper.y.toFloat() + 16, ink)
    }

    private fun Canvas.at(x: Double, scale: Float = 1f, draw: Canvas.() -> Unit) {
        save()
        translate(x.toFloat(), AnalogDecks.REEL_Y.toFloat())
        scale(scale, scale)
        draw()
        restore()
    }

    private fun Canvas.put(part: Part) {
        val to = part.place
        drawBitmap(
            part.bitmap,
            null,
            RectF(to.x.toFloat(), to.y.toFloat(), to.right.toFloat(), to.bottom.toFloat()),
            Paint(Paint.FILTER_BITMAP_FLAG)
        )
    }

    /** The middle of the cover, printed on what turns. */
    private fun Canvas.label(cover: Bitmap?, x: Float, y: Float, radius: Float) {
        val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
        paint.color = PLAIN
        if (cover != null) {
            val scale = 2 * radius / minOf(cover.width, cover.height)
            val shader = BitmapShader(cover, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP)
            shader.setLocalMatrix(
                Matrix().apply {
                    setScale(scale, scale)
                    postTranslate(x - cover.width * scale / 2, y - cover.height * scale / 2)
                }
            )
            paint.shader = shader
        }
        drawCircle(x, y, radius, paint)
    }

    private val PLAIN = Color.rgb(0xB5, 0x62, 0x3A)
    private val SPINDLE = Color.rgb(0xD8, 0xD8, 0xDC)
    private val INK = Color.rgb(0x22, 0x20, 0x1C)
}
