/*
 * AnalogArt.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import java.util.stream.IntStream
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.acos
import kotlin.math.atan2
import kotlin.math.ceil
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.floor
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sin
import kotlin.math.sqrt

/** Where something lies, in the units of the drawing. */
data class Place(val x: Double, val y: Double, val width: Double, val height: Double) {
    val centreX get() = x + width / 2
    val centreY get() = y + height / 2
    val right get() = x + width
    val bottom get() = y + height
    fun grown(by: Double) = Place(x - by, y - by, width + 2 * by, height + 2 * by)
}

/** A painted picture: premultiplied ARGB, and the place it covers. */
class ArtPicture(val place: Place, val width: Int, val height: Int, val argb: IntArray)

/** One pixel being painted, premultiplied, 0 to 1. */
@Suppress("MagicNumber")
class Ink {
    var r = 0.0
    var g = 0.0
    var b = 0.0
    var a = 0.0

    fun over(rgb: Int, strength: Double) {
        if (strength <= 0) return
        val alpha = min(strength, 1.0)
        val keep = 1 - alpha
        r = r * keep + ((rgb shr 16) and 255) / 255.0 * alpha
        g = g * keep + ((rgb shr 8) and 255) / 255.0 * alpha
        b = b * keep + (rgb and 255) / 255.0 * alpha
        a = a * keep + alpha
    }

    /** Cuts a hole. */
    fun clear(share: Double) {
        val keep = 1 - share.coerceIn(0.0, 1.0)
        r *= keep
        g *= keep
        b *= keep
        a *= keep
    }
}

/** What a pixel at a place looks like. An interface of its own, so that no number is boxed. */
fun interface Pixel {
    fun paint(ink: Ink, x: Double, y: Double)
}

/** A picture under construction. Each fill only touches its own part of it. */
@Suppress("MagicNumber")
class ArtCanvas(private val place: Place, val scale: Double) {
    private val w = max(1, (place.width * scale).roundToInt())
    private val h = max(1, (place.height * scale).roundToInt())
    private val pixels = FloatArray(w * h * 4)

    fun fill(where: Place, pixel: Pixel) {
        val left = max(0, floor((where.x - place.x) * scale).toInt() - 1)
        val right = min(w, ceil((where.right - place.x) * scale).toInt() + 1)
        val top = max(0, floor((where.y - place.y) * scale).toInt() - 1)
        val bottom = min(h, ceil((where.bottom - place.y) * scale).toInt() + 1)
        if (left >= right) return
        val rows = IntStream.range(top, max(top, bottom))
        (if (bottom - top > 60) rows.parallel() else rows).forEach { py ->
            val ink = Ink()
            var i = (py * w + left) * 4
            val y = place.y + (py + 0.5) / scale
            for (px in left until right) {
                ink.r = pixels[i].toDouble()
                ink.g = pixels[i + 1].toDouble()
                ink.b = pixels[i + 2].toDouble()
                ink.a = pixels[i + 3].toDouble()
                pixel.paint(ink, place.x + (px + 0.5) / scale, y)
                pixels[i] = ink.r.toFloat()
                pixels[i + 1] = ink.g.toFloat()
                pixels[i + 2] = ink.b.toFloat()
                pixels[i + 3] = ink.a.toFloat()
                i += 4
            }
        }
    }

    fun picture(): ArtPicture {
        fun byte(v: Float) = (v * 255 + 0.5f).toInt()
        val argb = IntArray(w * h) {
            val i = it * 4
            (byte(pixels[i + 3]) shl 24) or (byte(pixels[i]) shl 16) or
                (byte(pixels[i + 1]) shl 8) or byte(pixels[i + 2])
        }
        return ArtPicture(place, w, h, argb)
    }
}

/** Shapes, each the distance to its edge in units and negative inside, and light and colour. */
@Suppress("MagicNumber")
internal object Art {
    fun box(x: Double, y: Double, p: Place, corner: Double) =
        box(x, y, p.x, p.y, p.width, p.height, corner)

    @Suppress("LongParameterList")
    fun box(
        x: Double,
        y: Double,
        l: Double,
        t: Double,
        w: Double,
        h: Double,
        corner: Double
    ): Double {
        val qx = abs(x - l - w / 2) - w / 2 + corner
        val qy = abs(y - t - h / 2) - h / 2 + corner
        return hypot(max(qx, 0.0), max(qy, 0.0)) + min(max(qx, qy), 0.0) - corner
    }

    /** How much of a pixel lies inside the edge at distance [d]. */
    fun cover(d: Double, scale: Double) = (0.5 - d * scale).coerceIn(0.0, 1.0)

    /** A band along the inside of an edge. */
    fun edge(d: Double, width: Double, scale: Double) =
        cover(d, scale) * (1 + d / width).coerceIn(0.0, 1.0)

    /** A soft shadow that fades out over [reach] outside the edge. */
    fun soft(d: Double, reach: Double): Double {
        val t = (1 - d / reach).coerceIn(0.0, 1.0)
        return if (d <= 0) 1.0 else t * t
    }

    /** 1 on the side the light comes from, 0 on the other. */
    fun lit(dx: Double, dy: Double) = (-(dx + dy) / (abs(dx) + abs(dy) + 1e-6)).coerceIn(0.0, 1.0)

    fun mix(a: Int, b: Int, share: Double): Int {
        val t = share.coerceIn(0.0, 1.0)
        fun one(shift: Int): Int {
            val from = ((a shr shift) and 255).toDouble()
            val to = ((b shr shift) and 255).toDouble()
            return (from + (to - from) * t + 0.5).toInt() shl shift
        }
        return one(16) or one(8) or one(0)
    }

    private val spectrum =
        intArrayOf(0x9A7CF0, 0x5FA0F5, 0x5FE0C0, 0xC8EE7A, 0xFBD064, 0xF58A7E, 0xE77CC0)

    /** Violet at 0 through blue, green and yellow to red at 1, as on a disc. */
    fun spectrum(share: Double): Int {
        val t = share.coerceIn(0.0, 1.0) * (spectrum.size - 1)
        val i = min(t.toInt(), spectrum.size - 2)
        return mix(spectrum[i], spectrum[i + 1], t - i)
    }

    /** Smooth noise from 0 to 1, the same every time. */
    fun noise(x: Double, y: Double): Double {
        val fx = floor(x)
        val fy = floor(y)
        var tx = x - fx
        var ty = y - fy
        tx = tx * tx * (3 - 2 * tx)
        ty = ty * ty * (3 - 2 * ty)
        val ix = fx.toInt()
        val iy = fy.toInt()
        val top = at(ix, iy) + (at(ix + 1, iy) - at(ix, iy)) * tx
        val bottom = at(ix, iy + 1) + (at(ix + 1, iy + 1) - at(ix, iy + 1)) * tx
        return top + (bottom - top) * ty
    }

    private fun at(x: Int, y: Int): Double {
        var h = x * 374761393 + y * 668265263
        h = (h xor (h ushr 13)) * 1274126177
        return ((h xor (h ushr 16)) and 0xFFFF) / 65535.0
    }
}

/** Where the parts that move are, in a drawing 290 wide and 250 high. The same sums as Disctop. */
@Suppress("MagicNumber")
object AnalogDecks {
    const val RECORD_X = 125.0
    const val RECORD_Y = 125.0
    const val RECORD_R = 106.0
    const val LABEL_R = 40.0
    const val PIVOT_X = 257.0
    const val PIVOT_Y = 37.0
    const val ARM = 155.0
    private const val FIRST_GROOVE = 100.0
    private const val LAST_GROOVE = 48.0
    const val CD_X = 145.0
    const val CD_Y = 125.0
    const val CD_LABEL_R = 46.0
    const val LEFT_X = 90.0
    const val RIGHT_X = 200.0
    const val REEL_Y = 123.0
    const val FULL = 46.0
    const val EMPTY = 22.0

    /** How far the arm is turned from hanging straight down, with the needle on [part]. */
    fun needleAngle(part: Double): Double {
        val groove = FIRST_GROOVE + (LAST_GROOVE - FIRST_GROOVE) * part.coerceIn(0.0, 1.0)
        val dx = PIVOT_X - RECORD_X
        val dy = RECORD_Y - PIVOT_Y
        val gap = hypot(dx, dy)
        val aside = acos((gap * gap + ARM * ARM - groove * groove) / (2 * gap * ARM))
        return Math.toDegrees(atan2(dx, dy) - aside)
    }

    /** How thick the tape lies on both reels: what leaves one is on the other. */
    fun reels(part: Double): Pair<Double, Double> {
        fun radius(share: Double) = sqrt(EMPTY * EMPTY + share * (FULL * FULL - EMPTY * EMPTY))
        val p = part.coerceIn(0.0, 1.0)
        return radius(1 - p) to radius(p)
    }
}

/**
 * Paints the parts of the decks pixel by pixel at the size they are shown, so that a frame only
 * has to turn finished pictures. The light stays at the upper left while a disc turns.
 */
@Suppress("MagicNumber", "TooManyFunctions", "LongParameterList") // a drawing
object AnalogArt {
    private const val RX = AnalogDecks.RECORD_X
    private const val RY = AnalogDecks.RECORD_Y
    private const val PX = AnalogDecks.PIVOT_X
    private const val PY = AnalogDecks.PIVOT_Y
    private const val DX = AnalogDecks.CD_X
    private const val DY = AnalogDecks.CD_Y

    private fun part(l: Double, t: Double, w: Double, h: Double, scale: Double, pixel: Pixel) =
        Place(l, t, w, h).let { ArtCanvas(it, scale).apply { fill(it, pixel) }.picture() }

    /** The platter and the record on it, with its light. */
    fun platter(s: Double, vinyl: RecordColour = RecordColour.BLACK) =
        part(RX - 122, RY - 122, 246.0, 246.0, s) { ink, x, y ->
            val dx = x - RX
            val dy = y - RY
            val r = hypot(dx, dy)
            val a = atan2(dy, dx)
            ink.over(0x000000, 0.5 * Art.soft(hypot(dx - 3, dy - 4) - 114, 7.0))
            ink.over(
                Art.mix(0x55555A, 0xD6D6DC, 0.5 + 0.5 * cos(2 * (a + 0.8))),
                Art.cover(r - 115, s)
            )
            ink.over(0x151517, Art.cover(r - 113, s))
            val turn = a / (2 * PI) * 120
            val dot = abs(turn - floor(turn) - 0.5) - 0.22
            val rim = max(abs(r - 110.6) - 0.9, dot * 2 * PI * 110 / 120)
            ink.over(0xE8E8EC, 0.75 * Art.cover(rim, s))
            val on = Art.cover(r - AnalogDecks.RECORD_R, s)
            if (on > 0) {
                val groove = Art.noise(r * min(2.6, s * 0.8), 7.0)
                var gap = 0.0
                for (g in GAPS) gap = max(gap, Art.cover(abs(r - g) - 0.45, s))
                if (r < 46.5 || r > 102.5) gap = 1.0
                val sheen = abs(cos(a + 0.86)).pow(14) + 0.45 * abs(cos(a - 0.62)).pow(34)
                val fade = ((r - 40) / 30).coerceIn(0.0, 1.0)
                val lines = groove * (1 - gap)
                val shine = 0.045 + 0.05 * lines + sheen * fade * (0.2 + 0.2 * lines)
                ink.over(Art.mix(vinyl.dark, vinyl.light, shine), on)
                ink.over(
                    0xFFFFFF,
                    0.22 * Art.edge(r - AnalogDecks.RECORD_R, 0.9, s) * Art.lit(dx, dy)
                )
            }
        }

    private val GAPS = doubleArrayOf(88.0, 77.5, 68.0, 57.0)

    /** What turns on the record: a barely visible change of light, and the rim of the label. */
    fun recordTurning(s: Double) = part(RX - 106, RY - 106, 212.0, 212.0, s) { ink, x, y ->
        val r = hypot(x - RX, y - RY)
        val a = atan2(y - RY, x - RX)
        val on = Art.cover(r - 104, s) * Art.cover(43 - r, s)
        val seam = ((PI - abs(a)) * 3).coerceIn(0.0, 1.0)
        val fleck = Art.noise(r * 0.8 + 50, (a + PI) * 5).pow(7)
        ink.over(0xFFFFFF, on * (0.05 * max(0.0, cos(a)).pow(6) + 0.08 * fleck * seam))
        ink.over(0xEDE6D6, Art.cover(r - AnalogDecks.LABEL_R, s))
    }

    /** The arm hanging straight down from its pivot, weight and needle head included. */
    fun arm(s: Double) = part(PX - 22, PY - 36, 44.0, 212.0, s) { ink, x, y ->
        val dx = x - PX
        val dy = y - PY
        tube(ink, dx, s, Art.box(dx, dy, -7.5, -34.0, 15.0, 20.0, 3.0), 7.5, 0x2B2B2F, 0x9A9AA2)
        tube(ink, dx, s, Art.box(dx, dy, -2.6, -16.0, 5.2, 160.0, 2.6), 2.6, 0x6C6C72, 0xFAFAFC)
        disc(ink, dx, dy, s, 12.0, 0x3A3A3F, 0x8E8E96)
        disc(ink, dx, dy, s, 6.5, 0x9C9CA3, 0xF4F4F7)
        tube(ink, dx, s, Art.box(dx, dy, -4.0, 136.0, 8.0, 8.0, 1.5), 4.0, 0x55555A, 0xD0D0D6)
        tube(ink, dx, s, Art.box(dx, dy, -8.0, 143.0, 16.0, 25.0, 3.0), 8.0, 0x1E1E21, 0x5D5D65)
        ink.over(0xE8833A, Art.cover(Art.box(dx, dy, -4.5, 160.0, 9.0, 6.0, 1.2), s))
        tube(ink, dx, s, Art.box(dx, dy, 8.0, 147.0, 8.0, 2.4, 1.2), 14.0, 0x8A8A90, 0xE2E2E6)
    }

    fun armShadow(s: Double) = part(PX - 26, PY - 40, 52.0, 220.0, min(s, 2.0)) { ink, x, y ->
        val dx = x - PX
        val dy = y - PY
        val weight = Art.box(dx, dy, -7.5, -34.0, 15.0, 20.0, 3.0)
        val tube = Art.box(dx, dy, -2.6, -16.0, 5.2, 160.0, 2.6)
        val head = Art.box(dx, dy, -8.0, 143.0, 16.0, 25.0, 3.0)
        ink.over(0x000000, 0.45 * Art.soft(min(min(weight, tube), head), 4.5))
    }

    /** The well and the disc in it, with the rainbow, which stays where the light is. */
    fun cdWell(s: Double) = part(DX - 119, DY - 119, 238.0, 238.0, s) { ink, x, y ->
        val dx = x - DX
        val dy = y - DY
        val r = hypot(dx, dy)
        val a = atan2(dy, dx)
        ink.over(Art.mix(0x08090A, 0x6A6E76, 0.5 + 0.5 * sin(a - 0.8)), Art.cover(r - 116.5, s))
        ink.over(0x0E0F11, Art.cover(r - 114, s))
        ink.over(0x000000, 0.6 * Art.soft(hypot(dx - 2, dy - 3) - 106, 5.0))
        val disc = Art.cover(r - 106, s)
        if (disc <= 0) return@part
        val track = Art.noise(r * min(2.2, s * 0.8), 21.0) - 0.5
        val silver = 0.35 + 0.35 * cos(2 * (a + 0.95)) + 0.16 * track
        ink.over(Art.mix(0xA9AEB6, 0xE9ECF1, silver), disc)
        for (i in RAINBOWS.indices step 3) {
            val off = Math.IEEEremainder(a - RAINBOWS[i], 2 * PI) / RAINBOWS[i + 1]
            if (abs(off) >= 1) continue
            val on = disc * (1 - off * off).pow(1.5) * RAINBOWS[i + 2] *
                ((r - 47) / 14).coerceIn(0.0, 1.0) * ((106 - r) / 5).coerceIn(0.0, 1.0)
            ink.over(Art.spectrum(0.5 + 0.5 * off + 0.12 * (r - 76) / 30), on * 0.8)
            ink.over(0xFFFFFF, on * 0.35 * exp(-off * off * 14))
        }
        ink.over(0xFFFFFF, 0.75 * Art.edge(r - 106, 1.1, s) * Art.lit(dx, dy))
        ink.over(0x3C4048, 0.35 * Art.cover(abs(r - 103.2) - 0.35, s))
        ink.over(0x3C4048, 0.30 * Art.cover(abs(r - 47.4) - 0.6, s))
    }

    // Where each lies, how wide it is and how strong.
    private val RAINBOWS =
        doubleArrayOf(-1.05, 0.44, 0.85, 2.09, 0.44, 0.7, 0.35, 0.22, 0.4, -2.79, 0.22, 0.4)

    /** What turns with the disc: faint streaks and print, so that the silver is seen to move. */
    fun cdTurning(s: Double) = part(DX - 106, DY - 106, 212.0, 212.0, s) { ink, x, y ->
        val r = hypot(x - DX, y - DY)
        val a = atan2(y - DY, x - DX)
        val on = Art.cover(r - 102, s) * Art.cover(48 - r, s)
        ink.over(0xFFFFFF, on * 0.20 * abs(cos(a * 1.5 + 0.4)).pow(10))
        ink.over(0x20242C, on * 0.10 * abs(sin(a * 1.5 + 0.4)).pow(10))
        if (abs(a) < 0.75 && Art.noise((a + PI) * 60, 3.0) > 0.42) {
            ink.over(0x3A3F48, 0.28 * Art.cover(abs(r - 97) - 1.1, s))
        }
    }

    /** The clear middle of the disc and the spindle that holds it. */
    fun cdHub(s: Double) = part(DX - 22, DY - 22, 44.0, 44.0, s) { ink, x, y ->
        val dx = x - DX
        val dy = y - DY
        val r = hypot(dx, dy)
        val shine = Art.mix(0xB9BEC6, 0xF6F8FA, 0.5 + 0.5 * cos(2 * (atan2(dy, dx) + 0.9)))
        ink.over(shine, Art.cover(r - 19, s))
        ink.over(0x6B717B, 0.6 * Art.cover(abs(r - 18.4) - 0.5, s))
        ink.over(0x6B717B, 0.4 * Art.cover(abs(r - 14.5) - 0.4, s))
        ink.over(Art.mix(0x1A1C20, 0x3A3E45, 0.5 - 0.5 * (dx + dy) / 14), Art.cover(r - 9.5, s))
        for (i in 0 until 3) {
            val at = i * 2 * PI / 3
            val hole = hypot(dx - 6.6 * cos(at), dy - 6.6 * sin(at)) - 1.5
            ink.over(0xC8CCD3, Art.cover(hole, s))
        }
        ink.over(0x0B0C0E, Art.cover(r - 2.6, s))
    }

    private val SHELL = Place(0.0, 25.0, 290.0, 200.0)
    private val LABEL = Place(16.0, 41.0, 258.0, 128.0)

    /** Where the song's name goes on the label. */
    val PAPER = Place(26.0, 48.0, 238.0, 33.0)
    private val WINDOW = Place(46.0, 89.0, 198.0, 68.0)
    private val HOLES = doubleArrayOf(
        100.0, 207.0, 6.0, 190.0, 207.0, 6.0, 124.0, 213.0, 3.6, 166.0, 213.0, 3.6
    )
    private val SCREWS =
        doubleArrayOf(12.0, 37.0, 278.0, 37.0, 12.0, 213.0, 278.0, 213.0, 145.0, 197.0)

    private class Plastic(val dark: Int, val light: Int, val foot: Int, val footLight: Int)

    /** Ivory, or the [colour] that a mixtape has. */
    private fun plastic(colour: Int?) = if (colour == null) {
        Plastic(0xB9B3A3, 0xECE8DC, 0xA9A290, 0xD8D3C4)
    } else {
        Plastic(
            Art.mix(colour, 0x000000, 0.28),
            Art.mix(colour, 0xFFFFFF, 0.14),
            Art.mix(colour, 0x000000, 0.36),
            Art.mix(colour, 0xFFFFFF, 0.04)
        )
    }

    /** The shell; the tape is seen through its window. */
    fun cassetteShell(s: Double, colour: Int? = null): ArtPicture {
        val made = plastic(colour)
        return part(0.0, 0.0, 290.0, 250.0, s) { ink, x, y -> shell(ink, x, y, s, made) }
    }

    private fun shell(ink: Ink, x: Double, y: Double, s: Double, made: Plastic) {
        ink.over(0x000000, 0.45 * Art.soft(Art.box(x, y, 3.0, 30.0, 287.0, 197.0, 14.0), 6.0))
        val shell = Art.box(x, y, SHELL, 12.0)
        val speck = Art.noise(x * 1.9, y * 1.9) - 0.5
        val plastic = 0.72 - 0.42 * (y - 25) / 200 + 0.05 * speck
        ink.over(Art.mix(made.dark, made.light, plastic), Art.cover(shell, s))
        ink.over(0xFFFFFF, 0.65 * Art.edge(shell, 1.4, s) * Art.lit(x - 145, y - 125))
        ink.over(0x4A4436, 0.45 * Art.edge(shell, 2.2, s) * Art.lit(145 - x, 125 - y))
        val seam = abs(Art.box(x, y, 5.0, 30.0, 280.0, 190.0, 9.0)) - 0.35
        ink.over(0x6B6554, 0.35 * Art.cover(seam, s))
        // The raised part around the tape's opening.
        val foot = max(max(183 - y, y - 225), (abs(x - 145) - (71 + (y - 183) / 3)) * 0.95)
        ink.over(0x3A3528, 0.35 * Art.soft(foot - 0.5, 2.5))
        val lit = 0.8 - 0.6 * (y - 183) / 42
        ink.over(Art.mix(made.foot, made.footLight, lit), Art.cover(foot, s))
        ink.over(0xFFFFFF, 0.5 * Art.edge(foot, 1.0, s) * (if (y < 190) 1.0 else 0.2))
        for (i in HOLES.indices step 3) {
            val dx = x - HOLES[i]
            val dy = y - HOLES[i + 1]
            ink.over(0xFFFFFF, 0.5 * Art.cover(hypot(dx - 0.6, dy - 0.8) - HOLES[i + 2] - 0.4, s))
            ink.over(0x17140F, Art.cover(hypot(dx, dy) - HOLES[i + 2], s))
        }
        for (i in SCREWS.indices step 2) crossScrew(ink, x - SCREWS[i], y - SCREWS[i + 1], s)
        label(ink, x, y, s)
        val window = Art.box(x, y, WINDOW, 34.0)
        ink.over(0x0F0D0B, Art.cover(window - 2.4, s))
        ink.over(0xFFFFFF, 0.25 * Art.cover(abs(window - 2.4) - 0.35, s))
        ink.clear(Art.cover(window, s))
    }

    private fun label(ink: Ink, x: Double, y: Double, s: Double) {
        val shape = Art.box(x, y, LABEL, 6.0)
        val on = Art.cover(shape, s)
        if (on <= 0) return
        ink.over(0xB4564A, on)
        ink.over(0xFFFFFF, on * 0.10 * (1 - (y - 41) / 128))
        ink.over(0xFFFFFF, on * 0.75 * Art.cover(abs(y - 162.25) - 1.25, s))
        ink.over(0xFFFFFF, on * 0.45 * Art.cover(abs(y - 157.25) - 1.25, s))
        val paper = Art.box(x, y, PAPER, 3.0)
        ink.over(0x000000, on * 0.25 * Art.soft(paper - 0.5, 2.0))
        val grain = 0.5 + 0.5 * Art.noise(x * 1.2, y * 1.2)
        ink.over(Art.mix(0xEFEADB, 0xFBF9F1, grain), Art.cover(paper, s))
        ink.over(0xC4574B, 0.7 * Art.cover(max(paper + 3, abs(y - 68.5) - 0.3), s))
        ink.over(0x000000, 0.30 * Art.edge(shape, 1.0, s))
    }

    /** The dark inside behind the tape, seen through the window. */
    fun cassetteInside(s: Double) = part(44.0, 87.0, 202.0, 72.0, s) { ink, x, y ->
        val dark = Art.mix(0x141210, 0x37322C, 0.2 + 0.5 * (y - 89) / 68)
        ink.over(dark, Art.cover(Art.box(x, y, WINDOW, 34.0) - 1, s))
    }

    /** A full reel of tape around 0, 0; it is shrunk to what is wound. */
    fun tapePack(s: Double) = part(-47.0, -47.0, 94.0, 94.0, s) { ink, x, y ->
        val r = hypot(x, y)
        val layer = Art.noise(r * min(2.4, s * 0.8), 63.0)
        val sheen = abs(cos(atan2(y, x) + 0.86)).pow(10)
        val shine = 0.18 + 0.16 * layer + sheen * (0.22 + 0.2 * layer)
        ink.over(Art.mix(0x2C1A10, 0xA0765A, shine), Art.cover(r - AnalogDecks.FULL, s))
        ink.over(0x000000, 0.4 * Art.edge(r - AnalogDecks.FULL, 1.0, s))
    }

    /** The toothed hub a reel turns on, around 0, 0. */
    fun reelHub(s: Double) = part(-22.0, -22.0, 44.0, 44.0, s) { ink, x, y ->
        val r = hypot(x, y)
        ink.over(0x000000, 0.4 * Art.soft(r - 19.5, 2.0))
        ink.over(Art.mix(0xC9C4B6, 0xFBFAF5, 0.85 - 0.5 * abs(r - 14) / 7), Art.cover(r - 19.5, s))
        ink.over(0x8E8877, 0.6 * Art.cover(abs(r - 18.6) - 0.35, s))
        ink.over(0x8E8877, 0.55 * Art.cover(hypot(x - 15.6, y) - 1.5, s))
        ink.over(0x100E0C, Art.cover(r - 11.5, s))
        for (i in 0 until 6) {
            val at = i * 2 * PI / 6
            val along = x * cos(at) + y * sin(at)
            val across = -x * sin(at) + y * cos(at)
            val tooth = max(Art.box(along, across, 7.0, -1.5, 6.0, 3.0, 0.8), r - 12.5)
            ink.over(0xEDEADF, Art.cover(tooth, s))
        }
    }

    /** Light on the window, over the reels. */
    fun cassetteGlass(s: Double) = part(44.0, 87.0, 202.0, 72.0, s) { ink, x, y ->
        val window = Art.box(x, y, WINDOW, 34.0)
        val glass = Art.cover(window, s)
        ink.over(0x000000, glass * 0.5 * Art.soft(-window - 1, 5.0))
        ink.over(0xFFFFFF, glass * 0.13 * ((112 - y) / 18).coerceIn(0.0, 1.0))
        val slant = x + (y - 89) * 0.7
        val streaks = Art.cover(abs(slant - 175) - 11, s) + Art.cover(abs(slant - 195) - 3, s)
        ink.over(0xFFFFFF, glass * 0.07 * streaks)
    }

    private fun crossScrew(ink: Ink, dx: Double, dy: Double, s: Double) {
        val r = hypot(dx, dy)
        ink.over(0x3A3528, 0.7 * Art.cover(r - 4.6, s))
        ink.over(Art.mix(0x6F6F74, 0xDCDCE2, 0.5 - 0.09 * (dx + dy)), Art.cover(r - 3.9, s))
        val u = abs(dx + dy) * 0.707
        val v = abs(dx - dy) * 0.707
        ink.over(0x232326, Art.cover(max(min(u, v) - 0.6, r - 2.8), s))
    }

    /** Turned metal: two bright and two dark quarters. */
    private fun disc(
        ink: Ink,
        dx: Double,
        dy: Double,
        s: Double,
        radius: Double,
        dark: Int,
        light: Int
    ) {
        val d = hypot(dx, dy) - radius
        ink.over(Art.mix(dark, light, 0.5 + 0.5 * cos(2 * (atan2(dy, dx) + 0.8))), Art.cover(d, s))
        ink.over(0xFFFFFF, 0.35 * Art.edge(d, 0.8, s) * Art.lit(dx, dy))
    }

    /** A round bar seen from above, brightest left of its middle. */
    private fun tube(
        ink: Ink,
        dx: Double,
        s: Double,
        shape: Double,
        half: Double,
        dark: Int,
        light: Int
    ) {
        val t = dx / half + 0.35
        ink.over(Art.mix(dark, light, exp(-t * t * 2.6)), Art.cover(shape, s))
    }
}
