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

    /** Three of the cover's colours: its main one, then that of its top and bottom half. */
    fun palette(bitmap: Bitmap): IntArray {
        val pixels = sample(bitmap)
        val half = pixels.size / 2
        return intArrayOf(
            dominant(pixels),
            dominant(pixels.copyOfRange(0, half)),
            dominant(pixels.copyOfRange(half, pixels.size))
        )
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
    fun accent(surface: Int, onSurface: Int, cover: Int): Int {
        var step = 0f
        var colour = cover or OPAQUE
        while (ColorUtils.calculateContrast(colour, surface or OPAQUE) < MIN_CONTRAST &&
            step < 1f
        ) {
            step += STEP
            colour = ColorUtils.blendARGB(cover or OPAQUE, onSurface or OPAQUE, step)
        }
        return colour
    }

    /**
     * The cover colour as a page background: mixed into [base] as strongly as [text] on it
     * allows. Muted text, which is weaker, then still reaches 4.5:1.
     */
    fun wash(base: Int, text: Int, cover: Int): Int {
        var strength = WASH_STRENGTH
        while (strength > 0f) {
            val colour = ColorUtils.blendARGB(base or OPAQUE, cover or OPAQUE, strength)
            if (ColorUtils.calculateContrast(text or OPAQUE, colour) >= WASH_CONTRAST) return colour
            strength -= WASH_STEP
        }
        return base or OPAQUE
    }

    /** Large enough a picture to read colours from. */
    const val READ_PX = 96

    private const val WASH_STRENGTH = 0.6f
    private const val WASH_STEP = 0.05f
    private const val WASH_CONTRAST = 8.0
    private const val MIN_CONTRAST = 3.0
    private const val STEP = 0.1f
    private const val OPAQUE = 0xFF000000.toInt()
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
