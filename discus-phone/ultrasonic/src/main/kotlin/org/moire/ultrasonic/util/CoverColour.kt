/*
 * CoverColour.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import kotlin.math.abs
import kotlin.math.pow
import kotlin.math.roundToInt

/**
 * Turns a cover's dominant colour into the Complex accent (docs: UX-DESIGN.md section 2.2):
 * the groove's played part and the play button fill. Pure ARGB math, so it runs in JVM tests.
 *
 * 1. Cap HSL saturation at [MAX_SATURATION].
 * 2. Move HSL lightness in steps of 0.01 (down on light themes, up on dark) until the colour
 *    reaches [MIN_CONTRAST] against the surface and against the unplayed track.
 * 3. The icon on the fill is whichever of white and near-black contrasts more.
 */
object CoverColour {
    const val MAX_SATURATION = 0.75
    const val MIN_CONTRAST = 3.0

    // Complex surface and groove track colours (UX-DESIGN.md section 2.1).
    const val LIGHT_SURFACE = 0xFFEFECE6.toInt()
    const val LIGHT_TRACK = 0xFFCFCAC0.toInt()
    const val DARK_SURFACE = 0xFF1B1A18.toInt()
    const val DARK_TRACK = 0xFF46433E.toInt()
    const val ICON_WHITE = 0xFFFFFFFF.toInt()
    const val ICON_DARK = 0xFF141311.toInt()

    private const val STEP = 0.01
    private const val MAX_STEPS = 100
    private const val CHANNEL_MAX = 255.0
    private const val OPAQUE = 0xFF000000.toInt()
    private const val RED_SHIFT = 16
    private const val GREEN_SHIFT = 8
    private const val CHANNEL_MASK = 0xFF
    private const val HUE_SECTORS = 6.0

    // WCAG 2.x relative luminance.
    private const val LUMA_R = 0.2126
    private const val LUMA_G = 0.7152
    private const val LUMA_B = 0.0722
    private const val LINEAR_LIMIT = 0.03928
    private const val LINEAR_DIVISOR = 12.92
    private const val GAMMA_OFFSET = 0.055
    private const val GAMMA_SCALE = 1.055
    private const val GAMMA = 2.4
    private const val FLARE = 0.05

    /** The accent and the colour of the icon drawn on it. */
    data class Accent(val accent: Int, val onAccent: Int)

    fun accent(cover: Int, dark: Boolean): Accent {
        val surface = if (dark) DARK_SURFACE else LIGHT_SURFACE
        val track = if (dark) DARK_TRACK else LIGHT_TRACK
        val (h, s, l) = toHsl(cover)
        val saturation = minOf(s, MAX_SATURATION)
        val direction = if (dark) 1 else -1
        // Black and white always pass on these surfaces, so the walk ends by MAX_STEPS.
        val colour = (0..MAX_STEPS).asSequence()
            .map { fromHsl(h, saturation, (l + direction * it * STEP).coerceIn(0.0, 1.0)) }
            .first { contrast(it, surface) >= MIN_CONTRAST && contrast(it, track) >= MIN_CONTRAST }
        val icon = if (contrast(ICON_WHITE, colour) >= contrast(ICON_DARK, colour)) {
            ICON_WHITE
        } else {
            ICON_DARK
        }
        return Accent(colour, icon)
    }

    /** WCAG contrast ratio of two colours, 1 to 21. */
    fun contrast(a: Int, b: Int): Double {
        val la = luminance(a)
        val lb = luminance(b)
        return (maxOf(la, lb) + FLARE) / (minOf(la, lb) + FLARE)
    }

    fun luminance(colour: Int): Double {
        fun linear(channel: Int): Double {
            val c = channel / CHANNEL_MAX
            return if (c <= LINEAR_LIMIT) {
                c / LINEAR_DIVISOR
            } else {
                ((c + GAMMA_OFFSET) / GAMMA_SCALE).pow(GAMMA)
            }
        }
        return LUMA_R * linear(red(colour)) + LUMA_G * linear(green(colour)) +
            LUMA_B * linear(blue(colour))
    }

    private fun red(c: Int) = (c shr RED_SHIFT) and CHANNEL_MASK
    private fun green(c: Int) = (c shr GREEN_SHIFT) and CHANNEL_MASK
    private fun blue(c: Int) = c and CHANNEL_MASK

    /** Hue in sectors (0 until 6), saturation and lightness 0 to 1. */
    @Suppress("MagicNumber") // the hue sector numbers of the standard HSL conversion
    private fun toHsl(colour: Int): Triple<Double, Double, Double> {
        val r = red(colour) / CHANNEL_MAX
        val g = green(colour) / CHANNEL_MAX
        val b = blue(colour) / CHANNEL_MAX
        val max = maxOf(r, g, b)
        val min = minOf(r, g, b)
        val l = (max + min) / 2
        val d = max - min
        if (d == 0.0) return Triple(0.0, 0.0, l)
        val s = d / (1 - abs(2 * l - 1))
        val h = when (max) {
            r -> ((g - b) / d).mod(HUE_SECTORS)
            g -> (b - r) / d + 2
            else -> (r - g) / d + 4
        }
        return Triple(h, s, l)
    }

    @Suppress("MagicNumber") // the hue sector numbers of the standard HSL conversion
    private fun fromHsl(h: Double, s: Double, l: Double): Int {
        val c = (1 - abs(2 * l - 1)) * s
        val x = c * (1 - abs(h.mod(2.0) - 1))
        val m = l - c / 2
        val (r, g, b) = when (h.toInt()) {
            0 -> Triple(c, x, 0.0)
            1 -> Triple(x, c, 0.0)
            2 -> Triple(0.0, c, x)
            3 -> Triple(0.0, x, c)
            4 -> Triple(x, 0.0, c)
            else -> Triple(c, 0.0, x)
        }
        fun channel(v: Double) = ((v + m) * CHANNEL_MAX).roundToInt().coerceIn(0, CHANNEL_MASK)
        return OPAQUE or (channel(r) shl RED_SHIFT) or (channel(g) shl GREEN_SHIFT) or channel(b)
    }
}
