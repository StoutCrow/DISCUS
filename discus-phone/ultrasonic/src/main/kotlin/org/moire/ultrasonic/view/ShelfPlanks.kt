/*
 * ShelfPlanks.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view

import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Shader
import android.view.View
import androidx.core.view.children
import androidx.recyclerview.widget.RecyclerView
import org.moire.ultrasonic.R

/** Lighting mood for the physical shelf planks and recessed bays. */
enum class ShelfMood(val key: String, val label: String) {
    WARM("warm", "Warm"),
    STUDIO("studio", "Studio"),
    DARKROOM("darkroom", "Darkroom");

    fun next(): ShelfMood = entries[(ordinal + 1) % entries.size]

    companion object {
        fun parse(key: String?): ShelfMood = entries.firstOrNull { it.key == key } ?: WARM
    }
}

/** A plank from edge to edge under each row of cases. */
class ShelfPlanks(private val density: Float) : RecyclerView.ItemDecoration() {
    /** Draws planks, recessed shelf backdrops, and drop shadows when true. */
    var skeuomorphic: Boolean = true
    var mood: ShelfMood = ShelfMood.WARM
        set(value) {
            if (field == value) return
            field = value
            woodShader = buildWoodShader(value)
            backdropShader = null
        }

    private val plankHeight = PLANK_DP * density
    private val shadowHeight = SHADOW_DP * density
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val shaderMatrix = Matrix()

    private var woodShader = buildWoodShader(mood)

    private val shadowShader = LinearGradient(
        0f,
        0f,
        0f,
        shadowHeight,
        SHADOW_START,
        SHADOW_END,
        Shader.TileMode.CLAMP
    )

    private var backdropHeight = 0f
    private var backdropShader: LinearGradient? = null

    override fun onDraw(c: Canvas, parent: RecyclerView, state: RecyclerView.State) {
        if (!skeuomorphic) return
        var last = Float.NaN
        val wide = parent.width.toFloat()
        parent.children.forEach { row ->
            val picture = row.findViewById<View>(R.id.shelf_picture) ?: return@forEach
            val top = row.y + picture.bottom
            if (top == last) return@forEach
            last = top

            // Recessed shelf backdrop behind this row of cases.
            val rowTop = row.y
            val bayHeight = top - rowTop
            if (bayHeight > 0f) {
                val shader = backdropShaderFor(bayHeight)
                shaderMatrix.setTranslate(0f, rowTop)
                shader.setLocalMatrix(shaderMatrix)
                paint.shader = shader
                c.drawRect(0f, rowTop, wide, top, paint)
                paint.shader = null
            }

            // Walnut wood plank body.
            val plankBottom = top + plankHeight
            shaderMatrix.setTranslate(0f, top)
            woodShader.setLocalMatrix(shaderMatrix)
            paint.shader = woodShader
            c.drawRect(0f, top, wide, plankBottom, paint)
            paint.shader = null

            // Stylized wood-grain streaks.
            paint.color = palette.grainDark
            paint.strokeWidth = density
            c.drawLine(0f, top + 3f * density, wide, top + 3f * density, paint)
            paint.color = palette.grainLight
            c.drawLine(0f, top + 6f * density, wide, top + 6f * density, paint)

            // Top bevel highlight and bottom lip.
            paint.color = palette.light
            c.drawRect(0f, top, wide, top + 1.2f * density, paint)
            paint.color = palette.woodEdge
            c.drawRect(0f, plankBottom - density, wide, plankBottom, paint)

            // Soft under-shelf drop shadow.
            shaderMatrix.setTranslate(0f, plankBottom)
            shadowShader.setLocalMatrix(shaderMatrix)
            paint.shader = shadowShader
            c.drawRect(0f, plankBottom, wide, plankBottom + shadowHeight, paint)
            paint.shader = null
        }
    }

    private val palette get() = PALETTES.getValue(mood)

    private fun buildWoodShader(forMood: ShelfMood): LinearGradient {
        val p = PALETTES.getValue(forMood)
        return LinearGradient(
            0f,
            0f,
            0f,
            plankHeight,
            intArrayOf(p.woodTop, p.woodMid, p.woodBottom),
            floatArrayOf(0f, 0.45f, 1f),
            Shader.TileMode.CLAMP
        )
    }

    private fun backdropShaderFor(height: Float): LinearGradient {
        val current = backdropShader
        if (current != null && backdropHeight == height) return current
        val p = palette
        return LinearGradient(
            0f,
            0f,
            0f,
            height,
            p.bayTop,
            p.bayBottom,
            Shader.TileMode.CLAMP
        ).also {
            backdropHeight = height
            backdropShader = it
        }
    }

    private class MoodPalette(
        val woodTop: Int,
        val woodMid: Int,
        val woodBottom: Int,
        val woodEdge: Int,
        val light: Int,
        val grainDark: Int,
        val grainLight: Int,
        val bayTop: Int,
        val bayBottom: Int
    )

    private companion object {
        const val PLANK_DP = 10f
        const val SHADOW_DP = 8f
        const val SHADOW_START = 0x55000000
        const val SHADOW_END = 0x00000000
        val PALETTES = mapOf(
            ShelfMood.WARM to MoodPalette(
                woodTop = 0xFF7B5638.toInt(),
                woodMid = 0xFF634229.toInt(),
                woodBottom = 0xFF4A301D.toInt(),
                woodEdge = 0xFF332012.toInt(),
                light = 0xFF9E7752.toInt(),
                grainDark = 0x2E26150A,
                grainLight = 0x1FB38862,
                bayTop = 0x22180E07,
                bayBottom = 0x08180E07
            ),
            ShelfMood.STUDIO to MoodPalette(
                woodTop = 0xFF9E9689.toInt(),
                woodMid = 0xFF837B6F.toInt(),
                woodBottom = 0xFF686157.toInt(),
                woodEdge = 0xFF4A443D.toInt(),
                light = 0xFFD9D1C5.toInt(),
                grainDark = 0x242A2622,
                grainLight = 0x24FFFFFF,
                bayTop = 0x1AFFFFFF,
                bayBottom = 0x06FFFFFF
            ),
            ShelfMood.DARKROOM to MoodPalette(
                woodTop = 0xFF2D2320.toInt(),
                woodMid = 0xFF201917.toInt(),
                woodBottom = 0xFF15100E.toInt(),
                woodEdge = 0xFF0B0807.toInt(),
                light = 0xFF6E352B.toInt(),
                grainDark = 0x38080504,
                grainLight = 0x1FB84C39,
                bayTop = 0x302B0B08,
                bayBottom = 0x10180605
            )
        )
    }
}
