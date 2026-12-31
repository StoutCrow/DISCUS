/*
 * CoverColor.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import android.graphics.Bitmap
import androidx.core.graphics.ColorUtils

/** Colour taken from a cover. */
object CoverColor {
    /**
     * The cover's main colour, from a small copy of it: not an average, which turns a red,
     * yellow and black cover into brown-grey, but the strongest colour it is made of.
     */
    fun dominant(bitmap: Bitmap): Int = dominant(sample(bitmap))

    /** For the player's background: the main colour, that of the top and that of the bottom. */
    fun palette(bitmap: Bitmap): IntArray = palette(sample(bitmap))

    /**
     * Two colours that differ, the darker one on top: the main one and the strongest of another
     * hue, or the cover's dark where that is most of it. Else a darker shade of the main one.
     */
    fun palette(pixels: IntArray): IntArray {
        val main = dominant(pixels)
        val others = pixels.filter { chroma(it) >= MIN_CHROMA && hueGap(it, main) >= OTHER_HUE }
        val darks = pixels.filter { chroma(it) < MIN_CHROMA && brightness(it) < MIN_LIGHT * 2 }
        val group = if (others.size * HUE_WEIGHT >= darks.size) others else darks
        val second = group.takeIf { it.size >= pixels.size / OTHER_SHARE }
            ?.let { dominant(it.toIntArray()) }
            ?: ColorUtils.blendARGB(main, OPAQUE, SHADE)
        val (top, bottom) = listOf(main, second).sortedBy(::brightness)
        return intArrayOf(main, top, bottom)
    }

    private fun brightness(colour: Int): Int {
        val channels = listOf(colour shr RED_SHIFT, colour shr GREEN_SHIFT, colour)
            .map { it and CHANNEL }
        return (channels.max() + channels.min()) / 2
    }

    private fun chroma(colour: Int): Int {
        val r = colour shr RED_SHIFT and CHANNEL
        val g = colour shr GREEN_SHIFT and CHANNEL
        val b = colour and CHANNEL
        return maxOf(r, g, b) - minOf(r, g, b)
    }

    /** The hue in degrees; 0 for greys. */
    private fun hue(colour: Int): Float {
        val r = colour shr RED_SHIFT and CHANNEL
        val g = colour shr GREEN_SHIFT and CHANNEL
        val b = colour and CHANNEL
        val chroma = chroma(colour).toFloat()
        val sixth = when {
            chroma == 0f -> 0f
            r >= g && r >= b -> (g - b) / chroma
            g >= b -> GREEN + (b - r) / chroma
            else -> BLUE + (r - g) / chroma
        }
        return (sixth * SIXTH + CIRCLE) % CIRCLE
    }

    private fun hueGap(one: Int, other: Int): Float {
        val gap = kotlin.math.abs(hue(one) - hue(other))
        return minOf(gap, CIRCLE - gap)
    }

    private fun sample(bitmap: Bitmap): IntArray {
        val small = Bitmap.createScaledBitmap(bitmap, SAMPLE, SAMPLE, true)
        val readable = if (small.config == Bitmap.Config.HARDWARE) {
            small.copy(Bitmap.Config.ARGB_8888, false)
        } else {
            small
        }
        val pixels = IntArray(SAMPLE * SAMPLE)
        readable.getPixels(pixels, 0, SAMPLE, 0, 0, SAMPLE, SAMPLE)
        return pixels
    }

    /**
     * Like Palette's "vibrant" swatch: [pixels] are grouped into colour buckets, and the
     * bucket with the best mix of size and colourfulness wins; near-black and near-white
     * buckets don't count. A cover with no real colour (black and white photos) gives its
     * most common shade instead. The result is the mean of the winning bucket.
     */
    fun dominant(pixels: IntArray): Int {
        val buckets = Array(BUCKETS) { IntArray(BUCKET_FIELDS) }
        for (p in pixels) {
            val r = p shr RED_SHIFT and CHANNEL
            val g = p shr GREEN_SHIFT and CHANNEL
            val b = p and CHANNEL
            val key = (r shr QUANT shl (2 * BITS)) or (g shr QUANT shl BITS) or (b shr QUANT)
            val bucket = buckets[key]
            bucket[COUNT]++
            bucket[SUM_R] += r
            bucket[SUM_G] += g
            bucket[SUM_B] += b
        }
        val minCount = maxOf(2, pixels.size / MIN_SHARE)
        var vivid: IntArray? = null
        var vividScore = 0
        var common: IntArray? = null
        for (bucket in buckets) {
            val count = bucket[COUNT]
            if (count == 0) continue
            if (common == null || count > common[COUNT]) common = bucket
            val r = bucket[SUM_R] / count
            val g = bucket[SUM_G] / count
            val b = bucket[SUM_B] / count
            val high = maxOf(r, g, b)
            val low = minOf(r, g, b)
            val chroma = high - low
            val lightness = (high + low) / 2
            val usable = count >= minCount && chroma >= MIN_CHROMA &&
                lightness in MIN_LIGHT..MAX_LIGHT
            if (usable && count * chroma > vividScore) {
                vividScore = count * chroma
                vivid = bucket
            }
        }
        val pick = vivid ?: common ?: return OPAQUE
        val n = pick[COUNT]
        return OPAQUE or (pick[SUM_R] / n shl RED_SHIFT) or (pick[SUM_G] / n shl GREEN_SHIFT) or
            (pick[SUM_B] / n)
    }

    /**
     * The cover colour as an accent on [surface]: pulled towards [onSurface] until it has at
     * least 3:1 contrast (the minimum for icons and the progress bar), so dark or pale covers
     * still give a visible play button.
     */
    fun accent(surface: Int, onSurface: Int, cover: Int, contrast: Double = MIN_CONTRAST): Int {
        var step = 0f
        var colour = cover or OPAQUE
        while (ColorUtils.calculateContrast(colour, surface or OPAQUE) < contrast &&
            step < 1f
        ) {
            step += STEP
            colour = ColorUtils.blendARGB(cover or OPAQUE, onSurface or OPAQUE, step)
        }
        return colour
    }

    /**
     * The cover colour as the player's page: the same hue, deep enough for light [text] at 8:1,
     * so muted text still reaches 4.5:1. Brighter covers still give brighter pages.
     */
    fun wash(text: Int, cover: Int): Int {
        val hsl = FloatArray(HSL_PARTS)
        ColorUtils.colorToHSL(cover, hsl)
        // Near-black and near-white have a strong hue only by accident.
        val real = (chroma(cover) / FULL_HUE).coerceAtMost(1f)
        hsl[1] = real * (hsl[1] * RICHER).coerceAtMost(MOST_SATURATION)
        hsl[2] = DARKEST_PAGE + PAGE_RANGE * hsl[2]
        val page = ColorUtils.HSLToColor(hsl)
        var step = 0f
        var colour = page
        while (ColorUtils.calculateContrast(text or OPAQUE, colour) < WASH_CONTRAST && step < 1f) {
            step += WASH_STEP
            colour = ColorUtils.blendARGB(page, OPAQUE, step.coerceAtMost(1f))
        }
        return colour
    }

    /** The cover's colour, bright enough to fill a button on a dark page under a dark icon. */
    fun bright(cover: Int): Int {
        val hsl = FloatArray(HSL_PARTS)
        ColorUtils.colorToHSL(cover, hsl)
        val real = (chroma(cover) / FULL_HUE).coerceAtMost(1f)
        hsl[1] *= real
        // A grey button has to be lighter than a coloured one to look like a button.
        hsl[2] = hsl[2].coerceIn(BRIGHT_GREY + (BRIGHT - BRIGHT_GREY) * real, BRIGHTEST)
        return ColorUtils.HSLToColor(hsl)
    }

    /**
     * Three harmonious colours for the visualizer on a dark player background:
     * `[primary, secondary, highlight]`.
     */
    fun visualizerPalette(colours: IntArray?, fallback: Int): IntArray {
        val main = colours?.firstOrNull() ?: fallback
        val primary = bright(main)
        val contrasting = colours?.drop(1)?.maxByOrNull {
            hueGap(it, main) + kotlin.math.abs(brightness(it) - brightness(main)) * CONTRAST_WEIGHT
        }
        val secondary = if (
            contrasting != null &&
            hueGap(contrasting, main) >= HARMONY_HUE_GAP &&
            chroma(contrasting) >= MIN_CHROMA
        ) {
            bright(contrasting)
        } else {
            shiftHue(primary, ANALOGOUS_SHIFT)
        }
        val mixed = ColorUtils.blendARGB(primary, secondary, SECONDARY_BLEND)
        val highlight = ColorUtils.blendARGB(mixed, WHITE, HIGHLIGHT_WHITE)
        return intArrayOf(primary, secondary, highlight)
    }

    private fun shiftHue(colour: Int, degrees: Float): Int {
        val hsl = FloatArray(HSL_PARTS)
        ColorUtils.colorToHSL(colour, hsl)
        hsl[0] = (hsl[0] + degrees + CIRCLE) % CIRCLE
        if (hsl[1] < MIN_HARMONY_SAT) hsl[1] = MIN_HARMONY_SAT
        return ColorUtils.HSLToColor(hsl)
    }

    /** The contrast that text needs, for [accent]. */
    const val TEXT_CONTRAST = 4.5

    /** Large enough a picture to read colours from. */
    const val READ_PX = 96

    // Fitted to Amperfy's player: #171830 at the top and #6A1544 at the bottom for a navy and
    // magenta cover.
    private const val DARKEST_PAGE = 0.11f
    private const val PAGE_RANGE = 0.27f
    private const val RICHER = 1.35f
    private const val MOST_SATURATION = 0.75f
    private const val WASH_STEP = 0.05f
    private const val FULL_HUE = 48f
    private const val HSL_PARTS = 3
    private const val BRIGHT = 0.66f
    private const val BRIGHT_GREY = 0.82f
    private const val BRIGHTEST = 0.88f
    private const val SHADE = 0.7f
    private const val OTHER_HUE = 40f
    private const val OTHER_SHARE = 40
    private const val HUE_WEIGHT = 5
    private const val SIXTH = 60
    private const val GREEN = 2
    private const val BLUE = 4
    private const val CIRCLE = 360f
    private const val WASH_CONTRAST = 8.0
    const val MIN_CONTRAST = 3.0
    private const val STEP = 0.1f
    private const val OPAQUE = 0xFF000000.toInt()
    private const val WHITE = 0xFFFFFFFF.toInt()
    private const val CONTRAST_WEIGHT = 0.25f
    private const val HARMONY_HUE_GAP = 24f
    private const val ANALOGOUS_SHIFT = 42f
    private const val MIN_HARMONY_SAT = 0.35f
    private const val SECONDARY_BLEND = 0.35f
    private const val HIGHLIGHT_WHITE = 0.42f
    private const val SAMPLE = 32
    private const val CHANNEL = 0xFF
    private const val RED_SHIFT = 16
    private const val GREEN_SHIFT = 8

    // 4 bits per channel: 4096 buckets.
    private const val BITS = 4
    private const val QUANT = 8 - BITS
    private const val BUCKETS = 1 shl (3 * BITS)
    private const val BUCKET_FIELDS = 4
    private const val COUNT = 0
    private const val SUM_R = 1
    private const val SUM_G = 2
    private const val SUM_B = 3

    // A colour must cover at least 1/100 of the cover, differ from grey by this much
    // (max minus min channel, 0-255) and sit between near-black and near-white.
    private const val MIN_SHARE = 100
    private const val MIN_CHROMA = 48
    private const val MIN_LIGHT = 40
    private const val MAX_LIGHT = 225
}
