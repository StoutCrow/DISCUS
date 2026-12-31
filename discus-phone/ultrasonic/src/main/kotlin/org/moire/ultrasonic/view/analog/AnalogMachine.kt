/*
 * AnalogMachine.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.sin

/** What plays the song in Analog mode. */
enum class AnalogLook(val key: String) {
    VINYL("vinyl"),
    CD("cd"),
    CASSETTE("cassette");

    companion object {
        private const val CASSETTE_ERA_START = 1982
        private const val CD_ERA_START = 1993

        fun parse(key: String?): AnalogLook = entries.firstOrNull { it.key == key } ?: VINYL

        /**
         * Picks the matching physical deck by release [year] or [isMixtape]:
         * pre-1982 -> Vinyl, 1982-1992 -> Cassette, 1993+ -> CD,
         * mixtapes -> burned CD-R (when [fallback] is CD) or Cassette.
         */
        fun forEra(
            year: Int?,
            isMixtape: Boolean = false,
            fallback: AnalogLook = VINYL
        ): AnalogLook = when {
            isMixtape -> if (fallback == CD) CD else CASSETTE
            year != null && year > 0 && year < CASSETTE_ERA_START -> VINYL
            year != null && year in CASSETTE_ERA_START until CD_ERA_START -> CASSETTE
            year != null && year >= CD_ERA_START -> CD
            else -> fallback
        }
    }
}

/**
 * Where the parts of a machine are. The short side of the screen is [SHORT] units, about 1.5 dp
 * each on a phone, and the long side is whatever the phone has. The drawing and what answers a
 * finger both go by this.
 */
@Suppress("MagicNumber")
class MachineLayout(val look: AnalogLook, val width: Double, val height: Double) {
    val upright = height > width

    /** Where the drawing of [AnalogDecks] starts, and its size. */
    val deckScale: Double
    val deckX: Double
    val deckY: Double

    /** Around the controls: the turntable's metal sheet. */
    val panel: Place
    val door: Place
    val display: Place
    val meters: List<Place>
    val power: Place
    val looks: List<Place>
    val previous: Place
    val play: Place
    val next: Place

    /** Heart, shuffle, repeat, queue, more, full screen. */
    val small: List<Place>

    init {
        if (upright) {
            // The controls stand at the bottom, near the thumb; the display takes what is left.
            small = row(Place(20.0, height - 56, 230.0, 32.0), 6, 4.0)
            val keysY = height - 116
            previous = Place(20.0, keysY, 66.0, 50.0)
            play = Place(90.0, keysY, 90.0, 50.0)
            next = Place(184.0, keysY, 66.0, 50.0)
            val looksY = height - 166
            power = Place(20.0, looksY, 42.0, 34.0)
            looks = row(Place(70.0, looksY, 180.0, 34.0), 3, 4.0)
            var bottom = looksY - 12
            meters = if (look == AnalogLook.CASSETTE) {
                row(Place(20.0, bottom - 48, 230.0, 46.0), 2, 6.0)
            } else {
                emptyList()
            }
            if (meters.isNotEmpty()) bottom -= 60
            // A short phone gets a smaller deck before the display gets too small to read.
            val room = bottom - DISPLAY_MIN - 12
            val deckEnd: Double
            when (look) {
                AnalogLook.VINYL -> {
                    deckScale = min(0.88, (room - 12) / 232)
                    deckX = (width - 279 * deckScale) / 2 + 4
                    deckY = 8.0
                    deckEnd = deckY + 241 * deckScale + 5
                }

                AnalogLook.CD -> {
                    deckScale = min(0.98, (room - 12) / 248)
                    deckX = width / 2 - AnalogDecks.CD_X * deckScale
                    deckY = 12 + (123 - AnalogDecks.CD_Y) * deckScale
                    deckEnd = 12 + 246 * deckScale + 5
                }

                AnalogLook.CASSETTE -> {
                    deckScale = min(0.72, (room - 32) / 200)
                    deckX = width / 2 - 145 * deckScale
                    deckY = 23 - 25 * deckScale
                    deckEnd = 23 + 200 * deckScale + 13
                }
            }
            door = Place(14.0, 14.0, width - 28, 200 * deckScale + 18)
            panel = Place(10.0, deckEnd, width - 20, height - 12 - deckEnd)
            val top = deckEnd + if (look == AnalogLook.CASSETTE) 4 else 11
            display = Place(20.0, top, 230.0, bottom - top)
        } else {
            // Sideways: the deck on the left, everything else beside it.
            val left = 306.0
            val wide = width - 22 - left
            display = Place(left, 20.0, wide, 100.0)
            power = Place(left, 132.0, 38.0, 30.0)
            looks = row(Place(left + 46, 132.0, wide - 46, 30.0), 3, 4.0)
            meters = emptyList()
            val keysY = 176.0
            val third = (wide - 8) / 3.3
            previous = Place(left, keysY, third, 36.0)
            play = Place(left + third + 4, keysY, third * 1.3, 36.0)
            next = Place(left + third * 2.3 + 8, keysY, third, 36.0)
            small = row(Place(left, 220.0, wide, 30.0), 6, 4.0)
            deckScale = if (look == AnalogLook.CASSETTE) 0.9 else 1.0
            deckX = when (look) {
                AnalogLook.VINYL -> 14.0
                AnalogLook.CD -> 6.0
                AnalogLook.CASSETTE -> 152 - 145 * deckScale
            }
            deckY = if (look == AnalogLook.CASSETTE) 45 - 25 * deckScale else 8.0
            door = Place(152 - 138.0, 35.0, 276.0, 200.0)
            panel = Place(298.0, 9.0, width - 14 - 298, height - 23)
        }
    }

    private fun row(all: Place, n: Int, gap: Double): List<Place> {
        val each = (all.width - gap * (n - 1)) / n
        return List(n) { Place(all.x + it * (each + gap), all.y, each, all.height) }
    }

    /** A place on the deck's drawing, on the machine. */
    fun deck(p: Place) = Place(
        deckX + p.x * deckScale,
        deckY + p.y * deckScale,
        p.width * deckScale,
        p.height * deckScale
    )

    companion object {
        const val SHORT = 270.0
        private const val DISPLAY_MIN = 100.0
    }
}

/**
 * Draws the machine that a look plays on: a turntable, a CD player or a tape deck, with its
 * display and buttons. The same light as on the parts that turn. Only [part] of it is painted.
 */
@Suppress("MagicNumber", "TooManyFunctions") // a drawing
class AnalogMachine(
    private val at: MachineLayout,
    private val s: Double,
    part: Place = Place(0.0, 0.0, at.width, at.height),
    private val finish: DeckFinish = DeckFinish.WALNUT
) {
    private val whole = Place(0.0, 0.0, at.width, at.height)
    private val body = Place(4.0, 4.0, at.width - 8, at.height - 8)
    private val c = ArtCanvas(part, s)

    /** Everything that stands still. The deck's parts go on top, then text and icons. */
    fun draw(playing: Boolean): ArtPicture {
        c.fill(whole) { ink, _, _ -> ink.over(0x0A0A0B, 1.0) }
        when (at.look) {
            AnalogLook.VINYL -> turntable()
            AnalogLook.CD -> cdBody()
            AnalogLook.CASSETTE -> tapeBody()
        }
        display(at.display)
        controls(playing)
        return c.picture()
    }

    /** Over the turning parts: the CD player's lid or the tape deck's glass. */
    fun drawGlass(): ArtPicture {
        if (at.look == AnalogLook.CD) lid()
        if (at.look == AnalogLook.CASSETTE) {
            val inside = at.door.grown(-7.0)
            c.fill(inside) { ink, x, y ->
                val slant = x - at.door.x + (y - at.door.y) * 0.55
                fun band(from: Double, to: Double) =
                    ((slant - from) / 2).coerceIn(0.0, 1.0) * ((to - slant) / 2).coerceIn(0.0, 1.0)
                val shine = 0.055 * (band(54.0, 116.0) + 0.6 * band(124.0, 136.0)) + 0.03
                ink.over(0xFFFFFF, Art.cover(Art.box(x, y, inside, 5.0), s) * shine)
            }
        }
        return c.picture()
    }

    private fun lid() {
        val k = at.deckScale
        val cx = at.deckX + AnalogDecks.CD_X * k
        val cy = at.deckY + AnalogDecks.CD_Y * k
        c.fill(Place(cx - 124 * k, cy - 124 * k, 248 * k, 248 * k)) { ink, x, y ->
            val dx = (x - cx) / k
            val dy = (y - cy) / k
            val r = hypot(dx, dy)
            val rim = 0.55 * Art.cover(abs(r - 117.5) - 2, s * k)
            ink.over(Art.mix(0x9AA2AE, 0xFFFFFF, 0.5 + 0.5 * cos(2 * (atan2(dy, dx) + 0.8))), rim)
            // One broad reflection of a window, cut by a curve.
            val shine = Art.cover(r - 113, s * k) *
                ((hypot(dx - 70, dy - 90) - 150) / 5).coerceIn(0.0, 1.0)
            ink.over(0xFFFFFF, 0.10 * shine * (1.15 - r / 200).coerceIn(0.0, 1.0))
        }
    }

    private fun turntable() {
        plinth(body, 9.0)
        shadow(at.panel, 5.0, 0.8, 2.4, 0.75)
        brushed(at.panel, 5.0, 0xB9AF9C, 0xEDE4D2, 0x9A907D)
        corners(at.panel, 5.0) { x, y -> screw(x, y) }
        val k = at.deckScale
        val px = at.deckX + AnalogDecks.PIVOT_X * k
        val py = at.deckY + AnalogDecks.PIVOT_Y * k
        shadow(Place(px - 22 * k, py - 22 * k, 44 * k, 44 * k), 22 * k, 1.5, 4.0, 0.7)
        turned(px, py, 22 * k, 0x2A2A2E, 0x5A5A62)
        turned(px, py, 18 * k, 0x74747B, 0xD2D2D9)
        val rest = Place(px - 6 * k, py + 142 * k, 14 * k, 9 * k)
        shadow(rest, 2.5, 1.0, 3.0, 0.6)
        raised(rest, 2.5, 0x4A4A50, 0x1E1E21)
    }

    private fun cdBody() {
        brushed(body, 14.0, 0x34373D, 0x5A5F68, 0x1D1F23)
        val k = at.deckScale
        val cx = at.deckX + AnalogDecks.CD_X * k
        val cy = at.deckY + AnalogDecks.CD_Y * k
        raised(Place(cx - 26, 5.0, 52.0, 10.0), 3.0, 0x6A6F78, 0x2A2D32)
        shadow(Place(cx - 123 * k, cy - 123 * k, 246 * k, 246 * k), 123 * k, 1.5, 4.0, 0.6)
        turned(cx, cy, 122.5 * k, 0x2B2E33, 0x7C828C)
        // A joint between the two halves.
        val p = at.panel
        if (at.upright) {
            c.fill(Place(14.0, p.y + 1, at.width - 28, 2.0)) { ink, _, y ->
                ink.over(if (y < p.y + 2) 0x101114 else 0x7A808A, 0.8)
            }
        } else {
            c.fill(Place(p.x, 14.0, 2.0, at.height - 28)) { ink, x, _ ->
                ink.over(if (x < p.x + 1) 0x101114 else 0x7A808A, 0.8)
            }
        }
    }

    private fun tapeBody() {
        brushed(body, 6.0, 0xAEB1B6, 0xE4E6EA, 0x83868C)
        corners(body, 5.0) { x, y -> screw(x, y) }
        shadow(at.door, 9.0, 1.2, 3.0, 0.8)
        raised(at.door, 8.0, 0x3C3E43, 0x17181A)
        val inside = at.door.grown(-7.0)
        c.fill(inside) { ink, x, y ->
            val dark = Art.mix(0x3A342C, 0x0B0B0C, (y - inside.y) / inside.height * 1.3)
            ink.over(dark, Art.cover(Art.box(x, y, inside, 5.0), s))
        }
        innerShadow(inside, 5.0, 6.0, 0.8)
        at.meters.forEach(::meter)
        val wide = at.next.right - at.previous.x
        sunk(Place(at.previous.x, at.previous.y, wide, at.play.height).grown(4.0), 5.0, 0x121315)
    }

    /** A level meter's face; the needle turns about [meterPivot]. */
    private fun meter(p: Place) {
        raised(p, 4.0, 0x3A3C40, 0x141517)
        val face = p.grown(-3.0)
        val (nx, ny) = meterPivot(p)
        val u = p.height / 41
        c.fill(face) { ink, x, y ->
            val shape = Art.cover(Art.box(x, y, face, 2.5), s)
            val lit = exp(-hypot((x - nx) / (52 * u), (y - ny + 14 * u) / (34 * u)).pow(2))
            ink.over(Art.mix(0xC98F3F, 0xFFEBC0, 0.35 + 0.75 * lit), shape)
            val dx = (x - nx) / u
            val dy = (ny - y) / u
            val r = hypot(dx, dy) + 2.5
            val a = Math.toDegrees(atan2(dx, dy))
            if (abs(a) > 41) return@fill
            val step = abs(Math.IEEEremainder(a, 8.0)) * PI / 180 * r
            val tick = max(step - 0.35, abs(r - 40.5) - 2.6)
            val arc = abs(r - 37.5) - (if (a > 16) 1.1 else 0.35)
            val mark = max(Art.cover(tick, s * u), Art.cover(arc, s * u))
            ink.over(if (a > 16) 0xB3261E else 0x2B2118, mark)
        }
        innerShadow(face, 2.5, 4.0, 0.6)
    }

    private fun controls(playing: Boolean) {
        val onDark = at.look == AnalogLook.CD
        val top = if (onDark) 0x8A909B else 0xF1EFEA
        val bottom = if (onDark) 0x3B3F46 else 0xA9A69E
        rocker(at.power)
        at.looks.forEachIndexed { i, place ->
            val on = at.look.ordinal == i
            key(place, 3.5, top, bottom, on)
            lamp(place.centreX, place.y + 7, 2.2, 0xFFB347, on)
        }
        val tape = at.look == AnalogLook.CASSETTE
        val bigTop = if (tape) 0x55585E else top
        val bigBottom = if (tape) 0x1D1E21 else bottom
        key(at.previous, 5.0, bigTop, bigBottom, false)
        key(at.play, 5.0, bigTop, bigBottom, playing)
        key(at.next, 5.0, bigTop, bigBottom, false)
        at.small.forEach { key(it, 3.5, top, bottom, false) }
        val mark = if (at.look == AnalogLook.VINYL) 0x26262A else 0xF0F0F2
        skip(at.previous.centreX, at.previous.centreY, -1, mark)
        skip(at.next.centreX, at.next.centreY, 1, mark)
        val down = if (playing) 0.8 else 0.0
        playPause(at.play.centreX, at.play.centreY + down, playing, mark)
    }

    /** Dark glass in a sunken frame; the text goes on it. */
    private fun display(p: Place) {
        sunk(p.grown(3.0), 5.0, 0x0C0C0E)
        c.fill(p) { ink, x, y ->
            val glass = Art.cover(Art.box(x, y, p, 3.0), s)
            ink.over(Art.mix(0x15181A, 0x060708, (y - p.y) / p.height), glass)
        }
        innerShadow(p, 3.0, 5.0, 0.8)
        c.fill(p) { ink, x, y ->
            val slant = x - p.x + (y - p.y) * 0.9
            val glass = Art.cover(Art.box(x, y, p, 3.0), s)
            ink.over(0xFFFFFF, 0.045 * glass * ((slant - p.width * 0.8) / 1.5).coerceIn(0.0, 1.0))
        }
    }

    /** A two-way switch that is on: that half is pressed in, and its lamp is lit. */
    private fun rocker(p: Place) {
        sunk(p, 5.0, 0x0A0A0B)
        val cap = p.grown(-2.5)
        c.fill(cap) { ink, x, y ->
            val tilt = 1 - (x - cap.x) / cap.width
            val face = if (tilt > 0.5) 0.55 + 0.45 * tilt else 0.18 + 0.25 * tilt
            val shape = Art.box(x, y, cap, 3.2)
            val shade = face * (1.05 - 0.4 * (y - cap.y) / cap.height)
            ink.over(Art.mix(0x17171A, 0x6B6D74, shade), Art.cover(shape, s))
            ink.over(
                0xFFFFFF,
                0.30 * Art.edge(shape, 0.7, s) * (
                    if (y <
                        cap.centreY
                    ) {
                        1.0
                    } else {
                        0.15
                    }
                    )
            )
        }
        lamp(cap.x + cap.width * 0.76, cap.centreY, 3.0, 0x62F08A, true)
        val rx = cap.x + cap.width * 0.24
        c.fill(Place(rx - 4, cap.centreY - 4, 8.0, 8.0)) { ink, x, y ->
            val ring = abs(hypot(x - rx, y - cap.centreY) - 2.7) - 0.4
            ink.over(0xE8E8EC, 0.7 * Art.cover(ring, s))
        }
    }

    private fun key(p: Place, corner: Double, top: Int, bottom: Int, pressed: Boolean) {
        val hole = p.grown(1.0)
        c.fill(hole) { ink, x, y ->
            ink.over(0x08080A, 0.85 * Art.cover(Art.box(x, y, hole, corner + 1), s))
        }
        if (pressed) {
            val low = Place(p.x + 0.5, p.y + 0.9, p.width - 1, p.height - 1.2)
            val dark = Art.mix(bottom, 0x000000, 0.18)
            val light = Art.mix(top, bottom, 0.45)
            c.fill(low) { ink, x, y ->
                val face = Art.mix(dark, light, (y - low.y) / low.height)
                ink.over(face, Art.cover(Art.box(x, y, low, corner), s))
            }
            innerShadow(low, corner, 3.4, 0.55)
            return
        }
        shadow(p, corner, 1.4, 2.6, 0.6)
        raised(p, corner, top, bottom)
        // The slightly hollow top a finger rests in.
        val dish = p.grown(-2.6)
        val shade = Art.mix(top, bottom, 0.62)
        c.fill(dish) { ink, x, y ->
            val face = Art.mix(shade, top, (y - dish.y) / dish.height)
            ink.over(face, 0.55 * Art.cover(Art.box(x, y, dish, corner), s))
        }
    }

    private fun raised(p: Place, corner: Double, top: Int, bottom: Int) = c.fill(p) { ink, x, y ->
        val shape = Art.box(x, y, p, corner)
        ink.over(Art.mix(top, bottom, (y - p.y) / p.height), Art.cover(shape, s))
        val rim = (abs(y - p.centreY) / p.height * 2.4).coerceIn(0.0, 1.0)
        val edge = Art.edge(shape, 1.0, s) * rim
        if (y < p.centreY) ink.over(0xFFFFFF, 0.55 * edge) else ink.over(0x000000, 0.5 * edge)
    }

    private fun sunk(p: Place, corner: Double, colour: Int) {
        val lip = p.copy(y = p.y + 0.9)
        c.fill(p.grown(1.0)) { ink, x, y ->
            ink.over(0xFFFFFF, 0.35 * Art.cover(Art.box(x, y, lip, corner), s))
            ink.over(colour, Art.cover(Art.box(x, y, p, corner), s))
        }
        innerShadow(p, corner, 3.0, 0.9)
    }

    private fun shadow(p: Place, corner: Double, away: Double, reach: Double, strength: Double) {
        val moved = p.copy(x = p.x + away * 0.5, y = p.y + away)
        c.fill(p.grown(reach + away)) { ink, x, y ->
            ink.over(0x000000, strength * Art.soft(Art.box(x, y, moved, corner), reach))
        }
    }

    /** The shade of a frame on what lies inside it, deeper under the upper left edge. */
    private fun innerShadow(p: Place, corner: Double, reach: Double, strength: Double) {
        val moved = p.copy(x = p.x + reach * 0.35, y = p.y + reach * 0.55)
        c.fill(p) { ink, x, y ->
            val inside = Art.cover(Art.box(x, y, p, corner), s)
            val shade = Art.soft(-Art.box(x, y, moved, corner), reach)
            ink.over(0x000000, strength * inside * shade)
        }
    }

    private fun plinth(p: Place, corner: Double) {
        c.fill(p) { ink, x, y ->
            val grain = Art.noise(x * 0.011 + 3, y * 0.35) * 0.55 +
                Art.noise(x * 0.045, y * 1.7 + 40) * 0.45
            val wave = 0.5 + 0.5 * sin((y + 16 * Art.noise(x * 0.010, y * 0.028 + 9)) * 0.40)
            val pore = Art.noise(x * 0.10, y * 2.6 + 90).pow(6)
            val shape = Art.cover(Art.box(x, y, p, corner), s)
            // Paint and metal only shade down.
            val tone = if (finish.grain > 0) {
                0.18 + 0.48 * grain + 0.26 * wave
            } else {
                0.75 - 0.6 * (y - p.y) / p.height
            }
            val colour = Art.mix(finish.dark, finish.light, tone)
            val deep = Art.mix(finish.dark, 0x000000, 0.45)
            ink.over(Art.mix(colour, deep, 0.7 * pore * finish.grain), shape)
            ink.over(0xFFE9CF, 0.10 * shape * exp(-hypot((x - 60) / 190, (y - 10) / 110).pow(2)))
        }
        bevel(p, corner)
    }

    private fun brushed(p: Place, corner: Double, dark: Int, light: Int, shade: Int) {
        val fine = min(3.0, s * 0.8)
        c.fill(p) { ink, x, y ->
            val line = Art.noise(x * 0.018 + 11, y * fine) - 0.5
            val off = (x - p.x - p.width * 0.30 + (y - p.y) * 0.35) / (p.width * 0.62)
            val metal = Art.mix(dark, light, 0.12 + 0.75 * exp(-off * off) + 0.24 * line)
            ink.over(
                Art.mix(metal, shade, 0.5 * (y - p.y) / p.height),
                Art.cover(Art.box(x, y, p, corner), s)
            )
        }
        bevel(p, corner)
    }

    private fun bevel(p: Place, corner: Double) = c.fill(p) { ink, x, y ->
        val d = Art.box(x, y, p, corner)
        if (d < -3) return@fill
        val up = min(x - p.x, y - p.y)
        val down = min(p.right - x, p.bottom - y)
        val side = ((down - up) / (corner + 2)).coerceIn(-1.0, 1.0)
        if (side > 0) {
            ink.over(0xFFFFFF, 0.40 * side * Art.edge(d, 1.5, s))
        } else {
            ink.over(0x000000, -0.50 * side * Art.edge(d, 2.2, s))
        }
    }

    private fun turned(cx: Double, cy: Double, radius: Double, dark: Int, light: Int) {
        val round = Place(cx - radius, cy - radius, radius * 2, radius * 2)
        c.fill(round.grown(1.0)) { ink, x, y ->
            val dx = x - cx
            val dy = y - cy
            val r = hypot(dx, dy)
            if (r > radius + 1) return@fill
            val ring = 0.10 * (Art.noise(r * min(2.5, s * 0.8), 5.0) - 0.5)
            val shade = Art.mix(dark, light, 0.5 + 0.5 * cos(2 * (atan2(dy, dx) + 0.8)) + ring)
            val rim = 0.4 * Art.edge(r - radius, 0.8, s) * Art.lit(dx, dy)
            ink.over(Art.mix(shade, 0xFFFFFF, rim), Art.cover(r - radius, s))
        }
    }

    private fun lamp(cx: Double, cy: Double, radius: Double, colour: Int, on: Boolean) {
        val far = radius * 5
        c.fill(Place(cx - far, cy - far, far * 2, far * 2)) { ink, x, y ->
            val dx = x - cx
            val dy = y - cy
            val r = hypot(dx, dy)
            if (on) ink.over(colour, 0.45 * (1 - r / far).coerceIn(0.0, 1.0).pow(2))
            val spot = exp(-(hypot(dx + radius * 0.3, dy + radius * 0.35) / (radius * 0.6)).pow(2))
            val glass = if (on) {
                Art.mix(colour, 0xFFFFFF, 0.75 * spot)
            } else {
                Art.mix(0x2A2A2D, 0x77777D, 0.6 * spot)
            }
            ink.over(glass, Art.cover(r - radius, s))
        }
    }

    private fun screw(cx: Double, cy: Double) =
        c.fill(Place(cx - 4, cy - 4, 8.0, 8.0)) { ink, x, y ->
            val dx = x - cx
            val dy = y - cy
            val r = hypot(dx, dy)
            val slot = Art.cover(max(abs(dx * 0.6 - dy * 0.8) - 0.4, r - 2.2), s)
            val metal = Art.mix(0x66666B, 0xE8E8ED, 0.5 - 0.12 * (dx + dy))
            ink.over(
                Art.mix(metal, 0x1D1D20, slot),
                max(Art.cover(r - 2.6, s), 0.5 * Art.cover(r - 3.2, s))
            )
        }

    private inline fun corners(p: Place, inset: Double, at: (Double, Double) -> Unit) {
        for (x in listOf(p.x + inset, p.right - inset)) {
            for (y in listOf(p.y + inset, p.bottom - inset)) at(x, y)
        }
    }

    // The marks on the big keys, each a distance to its edge.

    /** Points right, its middle at 0. */
    private fun triangle(x: Double, y: Double, half: Double, long: Double) =
        max(-x - long / 2, (abs(y) * long + (x - long / 2) * half) / hypot(half, long))

    private fun playPause(cx: Double, cy: Double, playing: Boolean, colour: Int) =
        c.fill(Place(cx - 14, cy - 14, 28.0, 28.0)) { ink, x, y ->
            val dx = (x - cx) / MARK
            val dy = (y - cy) / MARK
            val shape = if (playing) {
                Art.box(abs(dx), dy, 1.4, -5.4, 3.2, 10.8, 0.6)
            } else {
                triangle(dx - 0.8, dy, 6.0, 10.5)
            }
            ink.over(colour, Art.cover(shape, s * MARK))
        }

    private fun skip(cx: Double, cy: Double, way: Int, colour: Int) =
        c.fill(Place(cx - 14, cy - 14, 28.0, 28.0)) { ink, x, y ->
            val dx = (x - cx) * way / MARK
            val dy = (y - cy) / MARK
            val arrows = min(triangle(dx + 3.2, dy, 4.0, 6.0), triangle(dx - 1.8, dy, 4.0, 6.0))
            val shape = min(arrows, Art.box(dx, dy, 4.8, -4.0, 1.5, 8.0, 0.4))
            ink.over(colour, Art.cover(shape, s * MARK))
        }

    companion object {
        private const val MARK = 1.5

        fun meterPivot(p: Place) = p.centreX to p.bottom + 8 * p.height / 41

        /** How far a meter's needle leans for a level from 0 to 1, in degrees from upright. */
        fun meterAngle(level: Double) = -40 + 80 * level.coerceIn(0.0, 1.0)
    }
}
